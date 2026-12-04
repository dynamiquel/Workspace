using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Submitted;

/// <summary>
/// Submitted changelists: a user filter over the current workspace, 50-row pages and a Go-to-CL box
/// that opens any changelist by number. An empty user filter shows everyone. UI-thread only.
/// </summary>
public sealed partial class SubmittedPanelViewModel : ViewModelBase, IDisposable
{
    public const int PageSize = 50;

    private readonly IChangelistService _changelists;
    private readonly SessionViewModel _session;
    private readonly IOperationQueue _queue;
    private readonly IChangeNotifier _notifier;
    private readonly IUiDispatcher _dispatcher;
    private readonly DocumentsViewModel _documents;
    private readonly DocumentFactory _documentsFactory;
    private readonly ToolMenuBuilder _tools;
    private readonly ILogger<SubmittedPanelViewModel> _logger;
    private static readonly TimeSpan FilterDelay = TimeSpan.FromMilliseconds(300);

    private int? _beforeChange;
    private int _refreshing;
    private bool _started;
    private bool _disposed;
    private bool _updatingFilter;
    private CancellationTokenSource? _filterCts;

    public SubmittedPanelViewModel(
        IChangelistService changelists,
        SessionViewModel session,
        IOperationQueue queue,
        IChangeNotifier notifier,
        IUiDispatcher dispatcher,
        DocumentsViewModel documents,
        DocumentFactory documentsFactory,
        ToolMenuBuilder tools,
        ILogger<SubmittedPanelViewModel> logger)
    {
        _changelists = changelists;
        _session = session;
        _queue = queue;
        _notifier = notifier;
        _dispatcher = dispatcher;
        _documents = documents;
        _documentsFactory = documentsFactory;
        _tools = tools;
        _logger = logger;
        Cards.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasCards));
            OnPropertyChanged(nameof(ShowEmpty));
        };
    }

    public ObservableCollection<SubmittedCardViewModel> Cards { get; } = [];

    [ObservableProperty]
    public partial SubmittedCardViewModel? SelectedCard { get; set; }

    /// <summary>The username to filter by. Empty means everyone; it starts as the connected user.</summary>
    [ObservableProperty]
    public partial string UserFilterText { get; set; } = "";

    partial void OnUserFilterTextChanged(string value)
    {
        if (_started && !_updatingFilter)
        {
            ScheduleUserFilterRefresh();
        }
    }

    [ObservableProperty]
    public partial string GoToChangeText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowEmpty))]
    public partial string? ErrorMessage { get; private set; }

    [ObservableProperty]
    public partial bool CanLoadMore { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public bool HasCards => Cards.Count > 0;

    public bool ShowEmpty => !IsLoading && !HasError && Cards.Count == 0;

    public async Task StartAsync()
    {
        if (_started)
        {
            return;
        }

        _notifier.Changed += OnChanged;
        _session.SessionChanged += OnSessionChanged;
        _updatingFilter = true;
        UserFilterText = _session.Context?.User ?? "";
        _updatingFilter = false;
        _started = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private Task RefreshNowAsync() => RefreshAsync();

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_disposed || !_session.IsReady || _session.Context is not { } ctx || !CanLoadMore
            || IsLoading || IsLoadingMore || _beforeChange is not { } before)
        {
            return;
        }

        IsLoadingMore = true;
        ErrorMessage = null;
        try
        {
            var page = await _queue.RunAsync("Loading more submitted changelists", OperationLane.Read,
                op => _changelists.GetSubmittedAsync(ctx, CurrentUser(), before, PageSize, op.CancellationToken),
                CancellationToken.None);
            if (!_disposed)
            {
                AddPage(page, replace: false);
            }
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            Log.LoadFailed(_logger, e);
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private Task ApplyUserFilterAsync()
    {
        CancelFilterDelay();
        return RefreshAsync();
    }

    [RelayCommand]
    private void GoToChange()
    {
        if (!int.TryParse(GoToChangeText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var change)
            || change <= 0)
        {
            ErrorMessage = "Enter a changelist number.";
            return;
        }

        if (!_session.IsReady)
        {
            ErrorMessage = "Connect to a server first.";
            return;
        }

        ErrorMessage = null;
        _documents.Open(_documentsFactory.CreateSubmittedChangelist(change), pin: false);
    }

    /// <summary>Single click previews the document; double click or Enter pins it.</summary>
    public void OpenCard(SubmittedCardViewModel card, bool pin)
    {
        ArgumentNullException.ThrowIfNull(card);
        _documents.Open(_documentsFactory.CreateSubmittedChangelist(card.Number), pin);
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_disposed || !_session.IsReady || _session.Context is not { } ctx)
        {
            return;
        }

        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var page = await _queue.RunAsync("Loading submitted changelists", OperationLane.Read,
                op => _changelists.GetSubmittedAsync(ctx, CurrentUser(), null, PageSize, op.CancellationToken), ct);
            if (!_disposed)
            {
                AddPage(page, replace: true);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                ErrorMessage = e.Message;
                Log.LoadFailed(_logger, e);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoading = false;
            }

            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _notifier.Changed -= OnChanged;
        _session.SessionChanged -= OnSessionChanged;
        CancelFilterDelay();
    }

    private string? CurrentUser() => string.IsNullOrWhiteSpace(UserFilterText) ? null : UserFilterText.Trim();

    private void AddPage(IReadOnlyList<ChangelistSummary> page, bool replace)
    {
        var selectedNumber = SelectedCard?.Number;
        if (replace)
        {
            Cards.Clear();
            _beforeChange = null;
        }

        foreach (var change in page.Where(change => Cards.All(card => card.Number != change.Number)))
        {
            var card = new SubmittedCardViewModel(change);
            card.SetBadges(_tools.CreateBadges(change.Description));
            Cards.Add(card);
        }

        if (page.Count > 0)
        {
            _beforeChange = page[^1].Number;
        }

        CanLoadMore = page.Count == PageSize && page[^1].Number > 1;
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(ShowEmpty));
        if (replace)
        {
            SelectedCard = Cards.FirstOrDefault(card => card.Number == selectedNumber) ?? Cards.FirstOrDefault();
        }
    }

    private void OnChanged(object? sender, ChangeScope scope)
    {
        if (scope is ChangeScope.Submitted)
        {
            _dispatcher.Post(() => _ = RefreshAsync());
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e) => _dispatcher.Post(() =>
    {
        _updatingFilter = true;
        UserFilterText = _session.Context?.User ?? "";
        _updatingFilter = false;
        _ = RefreshAsync();
    });

    private void ScheduleUserFilterRefresh()
    {
        CancelFilterDelay();
        var cts = _filterCts = new CancellationTokenSource();
        _ = RefreshAfterFilterDelayAsync(cts);
    }

    private async Task RefreshAfterFilterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(FilterDelay, cts.Token);
            if (!cts.IsCancellationRequested && !_disposed)
            {
                await RefreshAsync(cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_filterCts, cts))
            {
                _filterCts = null;
            }

            cts.Dispose();
        }
    }

    private void CancelFilterDelay()
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Loading submitted changelists failed")]
        public static partial void LoadFailed(ILogger logger, Exception exception);
    }
}
