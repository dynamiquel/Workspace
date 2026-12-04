using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Extensions;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.CodeReview;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// Pending CL document: header, opened files and the optional shelf. File clicks open the diff
/// document; the toolbar and row context menu run the changelist and file actions.
/// </summary>
public sealed partial class PendingChangelistDocumentViewModel(
    PendingChangelist pending,
    SessionViewModel session,
    IChangelistService changelists,
    IShelfMatchService shelfMatches,
    IOperationQueue queue,
    DocumentsViewModel documents,
    DocumentFactory documentsFactory,
    IPlatformService platform,
    IToastService toasts,
    ChangelistActions actions,
    ToolMenuBuilder tools,
    CodeReviewActions codeReview,
    ExplorerNavigationService navigation,
    ILogger<PendingChangelistDocumentViewModel> logger) : ViewModelBase, IDocumentViewModel
{
    public CodeReviewActions CodeReview { get; } = codeReview;

    private CancellationToken _lifetime;
    private CancellationTokenSource? _matchCts;
    private bool _disposed;

    public string Key { get; } = $"cl:{pending.Summary.Number}";

    public int Change { get; } = pending.Summary.Number;

    public string Title => pending.Summary.Number == 0
        ? "Default changelist"
        : $"Change {pending.Summary.Number.ToString(CultureInfo.InvariantCulture)}";

    public string? ToolTip => Summary.Description;

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberText), nameof(Description), nameof(UserText), nameof(ClientText),
                               nameof(DateText), nameof(ToolTip))]
    public partial ChangelistSummary Summary { get; private set; } = pending.Summary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadges))]
    public partial IReadOnlyList<BadgeViewModel> Badges { get; private set; } = [];

    public bool HasBadges => Badges.Count > 0;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public ObservableCollection<ChangelistFileRowViewModel> OpenedRows { get; } = [];

    public ObservableCollection<ChangelistFileRowViewModel> ShelvedRows { get; } = [];

    public bool HasOpenedFiles => OpenedRows.Count > 0;

    public bool HasShelvedFiles => ShelvedRows.Count > 0;

    public bool CanDeleteChange => Change != 0 && !HasOpenedFiles;

    public bool CanSubmit => HasOpenedFiles;

    public bool CanShelve => Change != 0 && HasOpenedFiles;

    public bool CanEditDescription => Change != 0;

    public string OpenedHeader => $"Opened - {OpenedRows.Count}";

    public string ShelvedHeader => $"Shelved - {ShelvedRows.Count}";

    public string NumberText => Summary.Number == 0 ? "default" : Summary.Number.ToString(CultureInfo.InvariantCulture);

    public string Description => string.IsNullOrWhiteSpace(Summary.Description) ? "(no description)" : Summary.Description;

    public string UserText => Summary.User;

    public string ClientText => Summary.Client;

    public string DateText => Summary.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

    public async Task LoadAsync(CancellationToken ct)
    {
        _lifetime = ct;
        if (session.IsReady)
        {
            await LoadCoreAsync(ct);
        }
    }

    public Task RefreshAsync(CancellationToken ct) => LoadCoreAsync(ct);

    [RelayCommand]
    private async Task CopyNumberAsync()
    {
        IsPreview = false;
        await platform.CopyTextAsync(NumberText);
        toasts.Show($"Copied {NumberText}", ToastKind.Success);
    }

    [RelayCommand(CanExecute = nameof(CanEditDescription))]
    private async Task EditDescriptionAsync()
    {
        if (await actions.EditDescriptionAsync(Change, Summary.Description, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (await actions.SubmitAsync(Change, _lifetime))
        {
            documents.Close(this);
        }
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        if (await actions.RevertAsync(Change, unchangedOnly: false, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task RevertUnchangedAsync()
    {
        if (await actions.RevertAsync(Change, unchangedOnly: true, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task ShelveAsync()
    {
        if (await actions.ShelveAsync(Change, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task DeleteShelfAsync()
    {
        if (await actions.DeleteShelfAsync(Change, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task UnshelveAsync()
    {
        if (await actions.UnshelveAsync(Change, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private async Task DeleteChangeAsync()
    {
        if (await actions.DeleteAsync(Change, _lifetime))
        {
            documents.Close(this);
        }
    }

    [RelayCommand]
    private async Task ResolveAllAsync()
    {
        if (await actions.ResolveAsync(Change, null, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    [RelayCommand]
    private Task OpenCodeReviewAsync() => CodeReview.OpenReviewAsync(Change, _lifetime);

    [RelayCommand]
    private Task CreateCodeReviewAsync() =>
        CodeReview.CreateReviewAsync(Change, Summary.Description, _lifetime);

    /// <summary>Opened file click: have vs the working file; shelved: have vs the shelf.</summary>
    public void OpenFile(ChangelistFileRowViewModel row, bool pin)
    {
        ArgumentNullException.ThrowIfNull(row);
        IsPreview = false;
        IDocumentViewModel document = row.IsShelvedFile
            ? documentsFactory.CreateShelvedDiff(Change, row)
            : documentsFactory.CreateOpenedDiff(Change, row);
        documents.Open(document, pin);
    }

    public async Task RevertFilesAsync(IReadOnlyList<ChangelistFileRowViewModel> rows, bool unchangedOnly)
    {
        var paths = OpenedPaths(rows);
        if (await actions.RevertFilesAsync(Change, paths, unchangedOnly, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public async Task ShelveFilesAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = OpenedPaths(rows);
        if (await actions.ShelveFilesAsync(Change, paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public async Task DeleteShelfFilesAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = rows.Where(row => row.IsShelvedFile).Select(row => row.DepotPath).Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        if (await actions.DeleteFilesFromShelfAsync(Change, paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public async Task MoveFilesAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = OpenedPaths(rows);
        if (paths.Count == 0)
        {
            await actions.MoveFilesAsync(Change, [], _lifetime);
            return;
        }

        if (await actions.MoveFilesAsync(Change, paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public void OpenHistory(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        foreach (var row in rows)
        {
            if (row.State is { } state)
            {
                var clientPath = state.ClientPath ?? session.Mapper?.DepotToClient(state.DepotPath);
                documents.Open(documentsFactory.CreateFile(
                    $"file:{state.DepotPath}", row.FileName, clientPath, state.DepotPath, state.LocalPath,
                    state.OpenType ?? state.HeadType, fromWorkspace: state.LocalPath is not null, state.OpenChange), pin: true);
            }
            else
            {
                documents.Open(documentsFactory.CreateFile(
                    $"file:{row.DepotPath}", row.FileName, clientPath: null, row.DepotPath, localPath: null,
                    row.ShelvedFile?.Type, fromWorkspace: false), pin: true);
            }
        }
    }

    public void OpenInEditor(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        foreach (var row in rows)
        {
            if (row.State?.LocalPath is { } localPath)
            {
                platform.OpenInEditor(localPath, null);
            }
        }
    }

    public void RevealInFileManager(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        foreach (var row in rows)
        {
            if (row.State?.LocalPath is { } localPath)
            {
                platform.RevealInFileManager(localPath);
            }
        }
    }

    public async Task CopyPathAsync(IReadOnlyList<ChangelistFileRowViewModel> rows, bool local)
    {
        var text = local
            ? rows.Select(row => row.State?.LocalPath).FirstOrDefault(path => path is not null)
            : rows.Select(row => row.DepotPath).FirstOrDefault();
        if (text is null)
        {
            return;
        }

        await platform.CopyTextAsync(text);
        toasts.Show($"Copied {text}", ToastKind.Success);
    }

    /// <summary>Context menu for the selected opened or shelved rows.</summary>
    public IReadOnlyList<MenuItemViewModel> BuildFileMenu(IReadOnlyList<ChangelistFileRowViewModel> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var opened = selected.Where(row => !row.IsShelvedFile).ToList();
        var shelved = selected.Where(row => row.IsShelvedFile).ToList();
        var hasOpened = opened.Count > 0;
        var hasShelved = shelved.Count > 0;

        var items = new List<MenuItemViewModel>
        {
            new("Open Diff", Command(() => OpenSelectedAsync(selected)), isEnabled: selected.Count == 1),
            MenuItemViewModel.Separator(),
            new("Revert", Command(() => RevertFilesAsync(opened, unchangedOnly: false)), isEnabled: hasOpened),
            new("Revert if unchanged", Command(() => RevertFilesAsync(opened, unchangedOnly: true)), isEnabled: hasOpened),
            new("Shelve this file", Command(() => ShelveFilesAsync(opened)),
                isEnabled: hasOpened && Change != 0),
            new("Delete from shelf", Command(() => DeleteShelfFilesAsync(shelved)), isEnabled: hasShelved),
            new("Move to CL...", Command(() => MoveFilesAsync(opened)), isEnabled: hasOpened),
            MenuItemViewModel.Separator(),
            new("Resolve (auto)", Command(() => ResolveFilesAsync(opened)), isEnabled: hasOpened),
            new("Merge manually...", Command(() => MergeManuallyAsync(selected)),
                isEnabled: selected.Count == 1 && opened.Count == 1 && IsText(opened[0])),
            new("Accept theirs", Command(() => AcceptTheirsAsync(opened)),
                isEnabled: opened.Count > 0 && opened.All(IsBinary)),
            new("Accept yours", Command(() => AcceptYoursAsync(opened)),
                isEnabled: opened.Count > 0 && opened.All(IsBinary)),
            MenuItemViewModel.Separator(),
            new("File history", Command(() => OpenHistoryAsync(selected))),
            new("Show in Depot Tree", Command(() => RevealInTreeAsync(selected, depot: true))),
            new("Show in Workspace Tree", Command(() => RevealInTreeAsync(selected, depot: false))),
            new("Show in OS File Manager", Command(() => RevealAsync(selected)),
                isEnabled: opened.Any(row => row.State?.LocalPath is not null)),
            new("Open in Editor", Command(() => OpenEditorAsync(selected)),
                isEnabled: opened.Any(row => row.State?.LocalPath is not null)),
            new("Copy Depot Path", Command(() => CopyPathAsync(selected, local: false))),
            new("Copy Local Path", Command(() => CopyPathAsync(selected, local: true)),
                isEnabled: opened.Any(row => row.State?.LocalPath is not null)),
        };

        if (tools.CreateSelection(
                Change,
                [.. selected.Select(row => row.DepotPath)],
                [.. opened.Where(row => row.State?.LocalPath is not null).Select(row => row.State!.LocalPath!)]) is { } selection)
        {
            var extensionItems = tools.BuildTree(ToolMenuContext.File, selection);
            if (extensionItems.Count > 0)
            {
                items.Add(MenuItemViewModel.Separator());
                items.AddRange(extensionItems);
            }
        }

        return items;
    }

    public void Dispose()
    {
        _disposed = true;
        _matchCts?.Cancel();
        _matchCts?.Dispose();
        _matchCts = null;
    }

    public async Task ResolveFilesAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = OpenedPaths(rows);
        if (await actions.ResolveAsync(Change, paths.Count == 0 ? null : paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public async Task AcceptTheirsAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = OpenedPaths(rows);
        if (await actions.AcceptTheirsAsync(paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    public async Task AcceptYoursAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        var paths = OpenedPaths(rows);
        if (await actions.AcceptYoursAsync(paths, _lifetime))
        {
            await LoadCoreAsync(_lifetime);
        }
    }

    private Task MergeManuallyAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        if (rows.Count == 1 && rows[0] is { IsShelvedFile: false, State: not null } row)
        {
            IsPreview = false;
            documents.Open(documentsFactory.CreateMerge(row), pin: false);
        }

        return Task.CompletedTask;
    }

    private static bool IsBinary(ChangelistFileRowViewModel row)
    {
        var type = row.State?.OpenType ?? row.State?.HeadType ?? row.ShelvedFile?.Type ?? "";
        var plus = type.IndexOf('+', StringComparison.Ordinal);
        var baseType = (plus < 0 ? type : type[..plus]).ToLowerInvariant();
        return baseType is "binary" or "ubinary" or "apple" or "resource";
    }

    private static bool IsText(ChangelistFileRowViewModel row) => !IsBinary(row);

    private async Task OpenSelectedAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        foreach (var row in rows)
        {
            OpenFile(row, pin: true);
        }

        await Task.CompletedTask;
    }

    private Task OpenHistoryAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        OpenHistory(rows);
        return Task.CompletedTask;
    }

    private Task RevealAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        RevealInFileManager(rows);
        return Task.CompletedTask;
    }

    private async Task RevealInTreeAsync(IReadOnlyList<ChangelistFileRowViewModel> rows, bool depot)
    {
        var path = rows
            .Select(row => row.State?.ClientPath ?? session.Mapper?.DepotToClient(row.DepotPath))
            .FirstOrDefault(candidate => candidate is not null);
        if (path is not null)
        {
            await navigation.RevealAsync(path, depot);
        }
    }

    private Task OpenEditorAsync(IReadOnlyList<ChangelistFileRowViewModel> rows)
    {
        OpenInEditor(rows);
        return Task.CompletedTask;
    }

    private AsyncRelayCommand Command(Func<Task> action) => new(action);

    private static List<string> OpenedPaths(IReadOnlyList<ChangelistFileRowViewModel> rows) =>
        [.. rows.Where(row => !row.IsShelvedFile).Select(row => row.DepotPath).Distinct(StringComparer.Ordinal)];

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        if (_disposed || session.Context is not { } ctx)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var number = Summary.Number;
            var files = await queue.RunAsync($"Loading changelist {number}", OperationLane.Read,
                                             op => changelists.GetPendingFilesAsync(ctx, number, op.CancellationToken), ct);
            if (_disposed || Summary.Number != number)
            {
                return;
            }

            Apply(files);
            StartShelfMatches(ctx, number, files, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || _disposed)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                ErrorMessage = e.Message;
                Log.LoadFailed(logger, Summary.Number, e);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoading = false;
            }
        }
    }

    private void Apply(ChangelistFiles files)
    {
        Summary = files.Summary;
        Badges = tools.CreateBadges(files.Summary.Description);
        var shelvedPaths = files.Shelved.Select(file => file.DepotPath).ToHashSet(StringComparer.Ordinal);
        var hasShelf = files.Shelved.Count > 0 || files.Summary.HasShelvedFiles;

        OpenedRows.Clear();
        foreach (var state in files.Opened)
        {
            OpenedRows.Add(new ChangelistFileRowViewModel(state, hasShelf, shelvedPaths.Contains(state.DepotPath)));
        }

        ShelvedRows.Clear();
        foreach (var file in files.Shelved)
        {
            ShelvedRows.Add(new ChangelistFileRowViewModel(file));
        }

        OnPropertyChanged(nameof(HasOpenedFiles));
        OnPropertyChanged(nameof(HasShelvedFiles));
        OnPropertyChanged(nameof(CanDeleteChange));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(CanShelve));
        OnPropertyChanged(nameof(CanEditDescription));
        OnPropertyChanged(nameof(OpenedHeader));
        OnPropertyChanged(nameof(ShelvedHeader));
        OnPropertyChanged(nameof(ToolTip));
    }

    private void StartShelfMatches(P4Context ctx, int number, ChangelistFiles files, CancellationToken ct)
    {
        _matchCts?.Cancel();
        _matchCts?.Dispose();
        _matchCts = null;
        if (files.Shelved.Count == 0 || !files.Summary.HasShelvedFiles)
        {
            return;
        }

        var cts = _matchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = MatchShelvesAsync(ctx, number, files, cts);
    }

    private async Task MatchShelvesAsync(P4Context ctx, int number, ChangelistFiles files, CancellationTokenSource cts)
    {
        try
        {
            var matches = await queue.RunAsync("Comparing shelved files", OperationLane.Read,
                op => shelfMatches.ComputeAsync(ctx, files, op.CancellationToken), cts.Token);
            if (_disposed || cts.IsCancellationRequested || Summary.Number != number)
            {
                return;
            }

            foreach (var row in ShelvedRows)
            {
                row.Match = matches.TryGetValue(row.DepotPath, out var match) ? match : ShelfMatch.Unknown;
            }

            foreach (var row in OpenedRows)
            {
                if (matches.TryGetValue(row.DepotPath, out var match))
                {
                    row.Match = match;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Log.ShelfMatchFailed(logger, number, e);
            foreach (var row in ShelvedRows)
            {
                row.Match = ShelfMatch.Unknown;
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load changelist {Change}")]
        public static partial void LoadFailed(ILogger logger, int change, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not compare the shelf of changelist {Change}")]
        public static partial void ShelfMatchFailed(ILogger logger, int change, Exception exception);
    }
}
