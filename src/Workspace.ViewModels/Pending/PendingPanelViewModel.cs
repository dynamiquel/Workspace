using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.CodeReview;

namespace Workspace.ViewModels.Pending;

/// <summary>
/// Pending changelist cards: one clamped poll loop, debounced refresh on Pending changes, cache-first
/// data and in-place card updates so selection and scroll survive.
/// </summary>
public sealed partial class PendingPanelViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(250);

    private readonly IChangelistService _changelists;
    private readonly SessionViewModel _session;
    private readonly IOperationQueue _queue;
    private readonly IChangeNotifier _notifier;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly IPlatformService _platform;
    private readonly IUiDispatcher _dispatcher;
    private readonly DocumentFactory _documentsFactory;
    private readonly DocumentsViewModel _documents;
    private readonly ChangelistActions _actions;
    private readonly ToolMenuBuilder _tools;
    private readonly CodeReviewActions _codeReview;
    private readonly IOptionsMonitor<P4Options> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<PendingPanelViewModel> _logger;

    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _debounce;
    private PeriodicTimer? _timer;
    private int _refreshing;
    private bool _started;
    private bool _focused = true;
    private DateTimeOffset _lastRefresh;
    private int? _selectChange;

    public PendingPanelViewModel(
        IChangelistService changelists,
        SessionViewModel session,
        IOperationQueue queue,
        IChangeNotifier notifier,
        IDialogService dialogs,
        IToastService toasts,
        IPlatformService platform,
        IUiDispatcher dispatcher,
        DocumentFactory documentsFactory,
        DocumentsViewModel documents,
        ChangelistActions actions,
        ToolMenuBuilder tools,
        CodeReviewActions codeReview,
        IOptionsMonitor<P4Options> options,
        TimeProvider time,
        ILogger<PendingPanelViewModel> logger)
    {
        _changelists = changelists;
        _session = session;
        _queue = queue;
        _notifier = notifier;
        _dialogs = dialogs;
        _toasts = toasts;
        _platform = platform;
        _dispatcher = dispatcher;
        _documentsFactory = documentsFactory;
        _documents = documents;
        _actions = actions;
        _tools = tools;
        _codeReview = codeReview;
        _options = options;
        _time = time;
        _logger = logger;

        Cards.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasCards));
            OnPropertyChanged(nameof(ShowEmpty));
        };
        _documents.PropertyChanged += OnDocumentsPropertyChanged;
    }

    public ObservableCollection<ChangelistCardViewModel> Cards { get; } = [];

    public CodeReviewActions CodeReview => _codeReview;

    /// <summary>Two-way with the card list; opening a CL document selects its card here.</summary>
    [ObservableProperty]
    public partial ChangelistCardViewModel? SelectedCard { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowEmpty))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public bool HasCards => Cards.Count > 0;

    public bool ShowEmpty => !IsLoading && !HasError && Cards.Count == 0;

    /// <summary>Starts the first refresh and the one polling loop. Called by the shell after the session is ready.</summary>
    public async Task StartAsync()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _lifetime = new CancellationTokenSource();
        _notifier.Changed += OnChanged;
        _session.SessionChanged += OnSessionChanged;
        await RefreshAsync(_lifetime.Token);
        _ = PollAsync(_lifetime.Token);
    }

    /// <summary>Focused and unfocused poll intervals come from settings; changing focus retunes the same loop.</summary>
    public void SetFocused(bool focused)
    {
        var regainedFocus = focused && !_focused;
        _focused = focused;
        if (_timer is { } timer)
        {
            try
            {
                timer.Period = PollInterval();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        // Focus refresh is rate-limited by the focused interval; the poll loop already waits for the next tick.
        if (regainedFocus && _started
            && _time.GetUtcNow() - _lastRefresh >= TimeSpan.FromSeconds(Math.Max(10, _options.CurrentValue.PendingRefreshSeconds)))
        {
            _ = RefreshAsync();
        }
    }

    /// <summary>Manual or scheduled refresh. Concurrent calls are dropped, so panels never stack queries.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (!_session.IsReady || _session.Context is not { } ctx)
        {
            return;
        }

        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        await _dispatcher.InvokeAsync(() =>
        {
            IsLoading = true;
            ErrorMessage = null;
        });

        try
        {
            var cached = await _queue.RunAsync("Loading pending changelists", OperationLane.Read,
                op => _changelists.GetCachedPendingAsync(ctx, allMyClients: false, op.CancellationToken), ct);
            if (cached is not null)
            {
                await _dispatcher.InvokeAsync(() => Apply(cached));
            }

            var fresh = await _queue.RunAsync("Refreshing pending changelists", OperationLane.Read,
                op => _changelists.GetPendingAsync(ctx, allMyClients: false, op.CancellationToken), ct);
            _lastRefresh = _time.GetUtcNow();
            await _dispatcher.InvokeAsync(() => Apply(fresh));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            await _dispatcher.InvokeAsync(() => ErrorMessage = e.Message);
            Log.RefreshFailed(_logger, e);
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => IsLoading = false);
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    [RelayCommand]
    private Task RefreshNowAsync() => RefreshAsync();

    [RelayCommand]
    private async Task CopyNumberAsync(ChangelistCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        await _platform.CopyTextAsync(card.NumberText);
        _toasts.Show($"Copied {card.NumberText}", ToastKind.Success);
    }

    [RelayCommand]
    private async Task NewChangelistAsync()
    {
        var description = await _dialogs.PromptTextAsync("New changelist", "Description", "", multiline: true);
        if (description is null || !_session.IsReady || _session.Context is not { } ctx)
        {
            return;
        }

        try
        {
            var number = await _queue.RunAsync("Creating a changelist", OperationLane.Write,
                op => _changelists.CreateAsync(ctx, description, op.CancellationToken),
                _lifetime?.Token ?? CancellationToken.None, showInUi: true);
            _toasts.Show($"Created changelist {number}", ToastKind.Success);
            await RefreshAsync();
            await _dispatcher.InvokeAsync(() => OpenNumber(number, pin: true));
        }
        catch (Exception e)
        {
            await _dialogs.ShowErrorAsync("New changelist", e.Message);
        }
    }

    /// <summary>Drag-and-drop target: moves the dropped opened files into <paramref name="card"/>.</summary>
    public async Task MoveFilesAsync(ChangelistCardViewModel card, IReadOnlyList<string> depotPaths)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (depotPaths.Count == 0 || !_session.IsReady || _session.Context is not { } ctx)
        {
            return;
        }

        try
        {
            await _queue.RunAsync($"Moving files to {card.NumberText}", OperationLane.Write,
                async op =>
                {
                    await _changelists.ReopenAsync(ctx, card.Number, depotPaths, op.CancellationToken);
                    return true;
                },
                _lifetime?.Token ?? CancellationToken.None, showInUi: true);
            _toasts.Show($"Moved {depotPaths.Count} {(depotPaths.Count == 1 ? "file" : "files")} to {card.NumberText}",
                         ToastKind.Success);
            await RefreshAsync();
        }
        catch (Exception e)
        {
            await _dialogs.ShowErrorAsync($"Move to {card.NumberText}", e.Message);
        }
    }

    /// <summary>Card context menu: the write actions plus extension tools.</summary>
    public IReadOnlyList<MenuItemViewModel> BuildCardMenu(ChangelistCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var number = card.Number;
        var items = new List<MenuItemViewModel>
        {
            new("Submit", new AsyncRelayCommand(() => SubmitCardAsync(card)), isEnabled: card.Pending.OpenedCount > 0),
            new("Edit description...", new AsyncRelayCommand(() => EditDescriptionAsync(card)), isEnabled: number != 0),
            MenuItemViewModel.Separator(),
            new("Revert all files", new AsyncRelayCommand(() => RevertAsync(card, unchangedOnly: false))),
            new("Revert unchanged files", new AsyncRelayCommand(() => RevertAsync(card, unchangedOnly: true))),
            new("Shelve", new AsyncRelayCommand(() => ShelveAsync(card)), isEnabled: number != 0 && card.Pending.OpenedCount > 0),
            new("Delete shelf", new AsyncRelayCommand(() => DeleteShelfAsync(card)), isEnabled: card.HasShelf),
            new("Unshelve into this CL...", new AsyncRelayCommand(() => UnshelveAsync(card))),
            new("Resolve all (auto)", new AsyncRelayCommand(() => ResolveCardAsync(card)),
                isEnabled: card.Pending.OpenedCount > 0),
            new("Delete CL", new AsyncRelayCommand(() => DeleteChangeAsync(card)),
                isEnabled: number != 0 && card.Pending.OpenedCount == 0),
            MenuItemViewModel.Separator(),
            new("Copy CL number", new AsyncRelayCommand(() => CopyNumberAsync(card)), isEnabled: true),
        };

        if (_codeReview.IsAvailable)
        {
            items.Add(MenuItemViewModel.Separator());
            items.Add(new("Open review in P4 Code Review", new AsyncRelayCommand(
                () => _codeReview.OpenReviewAsync(number, _lifetime?.Token ?? CancellationToken.None))));
            items.Add(new("Create review in P4 Code Review", new AsyncRelayCommand(
                () => _codeReview.CreateReviewAsync(number, card.Pending.Summary.Description, _lifetime?.Token ?? CancellationToken.None)),
                isEnabled: number != 0 && card.Pending.OpenedCount > 0));
        }

        if (_tools.CreateSelection(number) is { } selection)
        {
            var extensionItems = _tools.BuildTree(Core.Extensions.ToolMenuContext.Changelist, selection);
            if (extensionItems.Count > 0)
            {
                items.Add(MenuItemViewModel.Separator());
                items.AddRange(extensionItems);
            }
        }

        return items;
    }

    /// <summary>Single click previews the CL document; double click or Enter pins it.</summary>
    public void OpenCard(ChangelistCardViewModel card, bool pin)
    {
        ArgumentNullException.ThrowIfNull(card);
        _documents.Open(_documentsFactory.CreatePendingChangelist(card.Pending), pin);
    }

    private async Task SubmitCardAsync(ChangelistCardViewModel card)
    {
        if (await _actions.SubmitAsync(card.Number, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task EditDescriptionAsync(ChangelistCardViewModel card)
    {
        if (await _actions.EditDescriptionAsync(card.Number, card.Pending.Summary.Description, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task RevertAsync(ChangelistCardViewModel card, bool unchangedOnly)
    {
        if (await _actions.RevertAsync(card.Number, unchangedOnly, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task ShelveAsync(ChangelistCardViewModel card)
    {
        if (await _actions.ShelveAsync(card.Number, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task DeleteShelfAsync(ChangelistCardViewModel card)
    {
        if (await _actions.DeleteShelfAsync(card.Number, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task UnshelveAsync(ChangelistCardViewModel card)
    {
        if (await _actions.UnshelveAsync(card.Number, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task DeleteChangeAsync(ChangelistCardViewModel card)
    {
        if (await _actions.DeleteAsync(card.Number, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    private async Task ResolveCardAsync(ChangelistCardViewModel card)
    {
        if (await _actions.ResolveAsync(card.Number, null, _lifetime?.Token ?? CancellationToken.None))
        {
            await RefreshAsync();
        }
    }

    public void Dispose()
    {
        _notifier.Changed -= OnChanged;
        _session.SessionChanged -= OnSessionChanged;
        _documents.PropertyChanged -= OnDocumentsPropertyChanged;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _debounce?.Cancel();
        _debounce?.Dispose();
        _debounce = null;
        _timer?.Dispose();
        _timer = null;
    }

    private void Apply(IReadOnlyList<PendingChangelist> pending)
    {
        var existing = Cards.ToDictionary(card => card.Number);
        var ordered = new List<ChangelistCardViewModel>(pending.Count);
        foreach (var item in pending)
        {
            if (existing.TryGetValue(item.Summary.Number, out var card))
            {
                card.Update(item);
            }
            else
            {
                card = new ChangelistCardViewModel(item);
            }

            card.SetBadges(_tools.CreateBadges(item.Summary.Description));
            ordered.Add(card);
        }

        // Remove and move at most the cards that changed, so the list's scroll and selection survive a refresh.
        var wanted = ordered.Select(card => card.Number).ToHashSet();
        for (var index = Cards.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Cards[index].Number))
            {
                Cards.RemoveAt(index);
            }
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            var card = ordered[index];
            if (index < Cards.Count && Cards[index].Number == card.Number)
            {
                continue;
            }

            var existingIndex = -1;
            for (var candidate = index + 1; candidate < Cards.Count; candidate++)
            {
                if (Cards[candidate].Number == card.Number)
                {
                    existingIndex = candidate;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                Cards.Move(existingIndex, index);
            }
            else
            {
                Cards.Insert(index, card);
            }
        }

        TrySelectRequestedCard();
    }

    private void TrySelectRequestedCard()
    {
        if (_selectChange is not { } number)
        {
            return;
        }

        if (Cards.FirstOrDefault(card => card.Number == number) is { } card)
        {
            SelectedCard = card;
            _selectChange = null;
        }
    }

    private void OnDocumentsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DocumentsViewModel.Active)
            || _documents.Active is not PendingChangelistDocumentViewModel document)
        {
            return;
        }

        _selectChange = document.Change;
        TrySelectRequestedCard();
    }

    private void OpenNumber(int number, bool pin)
    {
        if (Cards.FirstOrDefault(card => card.Number == number) is { } card)
        {
            OpenCard(card, pin);
        }
    }

    private void OnChanged(object? sender, ChangeScope scope)
    {
        if (scope is ChangeScope.Pending)
        {
            _dispatcher.Post(ScheduleDebouncedRefresh);
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e) => _dispatcher.Post(() => _ = RefreshAsync());

    private void ScheduleDebouncedRefresh()
    {
        _debounce?.Cancel();
        _debounce?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime?.Token ?? CancellationToken.None);
        _debounce = cts;
        _ = DebounceAsync(cts);
    }

    private async Task DebounceAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(DebounceDelay, _time, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                await RefreshAsync(cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_debounce, cts))
            {
                _debounce = null;
            }

            cts.Dispose();
        }
    }

    private async Task PollAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PollInterval(), _time);
        _timer = timer;
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_session.IsReady)
                {
                    await RefreshAsync(ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _timer = null;
        }
    }

    private TimeSpan PollInterval()
    {
        var options = _options.CurrentValue;
        var seconds = _focused
            ? Math.Max(10, options.PendingRefreshSeconds)
            : Math.Max(60, options.UnfocusedRefreshSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing pending changelists failed")]
        public static partial void RefreshFailed(ILogger logger, Exception exception);
    }
}
