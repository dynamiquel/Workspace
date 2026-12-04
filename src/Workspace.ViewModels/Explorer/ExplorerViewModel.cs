using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Backend;
using Workspace.Core.Extensions;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Explorer;

/// <summary>
/// The explorer panel: Depot/Workspace trees, their context menus and the file actions.
/// UI-thread only; all p4 and disk work goes through the operation queue or the trees' background loaders.
/// </summary>
public sealed partial class ExplorerViewModel : ViewModelBase, IDisposable
{
    public const string ShowLocalOnlyText = "Show local-only files";
    private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(250);

    private readonly SessionViewModel _session;
    private readonly IFileActionsService _actions;
    private readonly IReconcileService _reconcile;
    private readonly IChangelistService _changelists;
    private readonly IOperationQueue _queue;
    private readonly IDialogService _dialogs;
    private readonly IPlatformService _platform;
    private readonly IToastService _toasts;
    private readonly DocumentsViewModel _documents;
    private readonly DocumentFactory _documentFactory;
    private readonly ToolMenuBuilder _tools;
    private readonly IChangeNotifier _notifier;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ExplorerViewModel> _logger;
    private readonly HashSet<string> _changedPaths = new(StringComparer.Ordinal);
    private CancellationTokenSource? _rootCts;
    private CancellationTokenSource? _refreshCts;
    private string? _activeFilePath;
    private bool _refreshAll;
    private bool _started;
    private bool _updatingPathText;

    public ExplorerViewModel(
        SessionViewModel session,
        DepotTreeViewModel depot,
        WorkspaceTreeViewModel workspace,
        IFileActionsService actions,
        IReconcileService reconcile,
        IChangelistService changelists,
        IOperationQueue queue,
        IDialogService dialogs,
        IPlatformService platform,
        IToastService toasts,
        DocumentsViewModel documents,
        DocumentFactory documentFactory,
        ToolMenuBuilder tools,
        IChangeNotifier notifier,
        IUiDispatcher dispatcher,
        ExplorerNavigationService navigation,
        IOptionsMonitor<UiState> uiState,
        ILogger<ExplorerViewModel> logger)
    {
        _session = session;
        Depot = depot;
        Workspace = workspace;
        _actions = actions;
        _reconcile = reconcile;
        _changelists = changelists;
        _queue = queue;
        _dialogs = dialogs;
        _platform = platform;
        _toasts = toasts;
        _documents = documents;
        _documentFactory = documentFactory;
        _tools = tools;
        _notifier = notifier;
        _dispatcher = dispatcher;
        _logger = logger;
        navigation.Navigate = RevealFromDocumentAsync;

        var state = uiState.CurrentValue;
        Mode = ParseMode(state.ExplorerMode);
        ShowLocalOnlyFiles = state.ShowLocalOnlyFiles;
        Workspace.SetShowLocalOnly(ShowLocalOnlyFiles);
        Depot.ContextMenuBuilder = BuildContextMenu;
        Workspace.ContextMenuBuilder = BuildContextMenu;
        Depot.Activated += OnActivated;
        Workspace.Activated += OnActivated;
        Depot.Tree.PropertyChanged += OnTreePropertyChanged;
        Workspace.Tree.PropertyChanged += OnTreePropertyChanged;
        session.SessionChanged += OnSessionChanged;
        notifier.Changed += OnChanged;
        documents.PropertyChanged += OnDocumentsPropertyChanged;
        ApplySession();
    }

    public DepotTreeViewModel Depot { get; }

    public WorkspaceTreeViewModel Workspace { get; }

    public ExplorerTreeViewModel ActiveTree => Mode == ExplorerMode.Depot ? Depot : Workspace;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDepotMode), nameof(IsWorkspaceMode), nameof(ActiveTree), nameof(OtherTreeName))]
    public partial ExplorerMode Mode { get; private set; }

    public bool IsDepotMode => Mode == ExplorerMode.Depot;

    public bool IsWorkspaceMode => Mode == ExplorerMode.Workspace;

    public string OtherTreeName => IsDepotMode ? "Workspace" : "Depot";

    [ObservableProperty]
    public partial string PathText { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowLocalOnlyFiles { get; set; }

    partial void OnModeChanged(ExplorerMode value) => UpdatePathText();

    partial void OnShowLocalOnlyFilesChanged(bool value)
    {
        Workspace.SetShowLocalOnly(value);
        if (_started && IsWorkspaceMode)
        {
            _ = RefreshWorkspaceAsync();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    public partial string? LoadError { get; private set; }

    public bool HasLoadError => LoadError is not null;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Called after the session starts, so the trees load once and not before a connection exists.</summary>
    public async Task LoadAsync()
    {
        _started = true;
        ApplySession();
        await LoadActiveAsync();
        if (_activeFilePath is { } path)
        {
            await RevealIfNeededAsync(ActiveTree, path);
        }

        UpdatePathText();
    }

    [RelayCommand]
    private Task SetModeAsync(ExplorerMode mode) => Mode == mode ? Task.CompletedTask : SwitchModeAsync(mode);

    /// <summary>F5 on the panel: reload the selected row's folder, or the root when nothing is selected.</summary>
    [RelayCommand]
    private Task RefreshActiveAsync() =>
        ActiveTree.SelectedRow is null ? LoadActiveAsync() : ActiveTree.RefreshSelectedAsync();

    [RelayCommand]
    private Task RetryAsync() => LoadActiveAsync();

    /// <summary>Finds a depot, local or client-root-relative path and selects it in the matching tree.</summary>
    [RelayCommand]
    private async Task GoToPathAsync()
    {
        var text = PathText.Trim().Trim('"');
        if (text.Length == 0)
        {
            return;
        }

        if (!_session.IsReady || _session.Client is not { } client || _session.Mapper is not { } mapper)
        {
            _toasts.Show("Connect to a server before finding a path.", ToastKind.Warning);
            return;
        }

        try
        {
            if (text.StartsWith("//", StringComparison.Ordinal))
            {
                var depotInput = text.TrimEnd('/');
                if (depotInput.EndsWith("/...", StringComparison.Ordinal))
                {
                    depotInput = depotInput[..^4];
                }

                var clientPrefix = $"//{client.Name}";
                var clientPath = string.Equals(depotInput, clientPrefix, StringComparison.OrdinalIgnoreCase)
                                 || depotInput.StartsWith(clientPrefix + "/", StringComparison.OrdinalIgnoreCase)
                    ? depotInput
                    : mapper.DepotToClient(depotInput) ?? mapper.DepotToClientDir(depotInput);
                if (clientPath is null)
                {
                    _toasts.Show($"{text} is not mapped by this workspace.", ToastKind.Warning);
                    return;
                }

                await RevealFromDocumentAsync(clientPath, depotMode: true);
                return;
            }

            var localPath = IsAbsoluteLocalPath(text) ? text : P4Path.Combine(client.Root, text);
            var localClientPath = mapper.LocalToClient(localPath, client.Root)
                                  ?? mapper.LocalToClient(text, client.Root);
            if (localClientPath is null)
            {
                _toasts.Show($"{text} is not inside {client.Root}.", ToastKind.Warning);
                return;
            }

            await RevealFromDocumentAsync(localClientPath, depotMode: false);
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "Find path", e);
            _toasts.Show(e.Message, ToastKind.Error);
        }
    }

    public void Dispose()
    {
        _started = false;
        _session.SessionChanged -= OnSessionChanged;
        _notifier.Changed -= OnChanged;
        _documents.PropertyChanged -= OnDocumentsPropertyChanged;
        Depot.Activated -= OnActivated;
        Workspace.Activated -= OnActivated;
        Depot.Tree.PropertyChanged -= OnTreePropertyChanged;
        Workspace.Tree.PropertyChanged -= OnTreePropertyChanged;
        _rootCts?.Cancel();
        _rootCts?.Dispose();
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
    }

    /// <summary>Context menu for a row: actions valid for its state, then the extension tools.</summary>
    public IReadOnlyList<MenuItemViewModel> BuildContextMenu(FlatTreeRow row)
    {
        if (row is not FlatTreeRow<ExplorerNodeViewModel> nodeRow)
        {
            return [];
        }

        var node = nodeRow.Node;
        var items = node.IsFolder ? FolderMenu(node) : FileMenu(node);
        if (_tools.CreateSelection(node.State?.OpenChange, DepotPaths(node), LocalPaths(node)) is { } selection)
        {
            var tools = _tools.BuildTree(node.IsFolder ? ToolMenuContext.Folder : ToolMenuContext.File, selection);
            if (tools.Count > 0)
            {
                items.Add(MenuItemViewModel.Separator());
                items.AddRange(tools);
            }
        }

        return items;
    }

    private List<MenuItemViewModel> FileMenu(ExplorerNodeViewModel node)
    {
        var state = node.State;
        return
        [
            new MenuItemViewModel("History", Command("History", _ => OpenFileHistoryAsync(node))),
            new MenuItemViewModel("Open in Editor", Command("Open in Editor", _ => OpenInEditorAsync(node)),
                                  isEnabled: FileMenuRules.CanOpenInEditor(node)),
            MenuItemViewModel.Separator(),
            new MenuItemViewModel("Check Out", Command("Check Out", _ => EditAsync(node)),
                                  FileMenuRules.CanCheckOut(state) ? null : "Only synced files that are not open can be checked out.",
                                  FileMenuRules.CanCheckOut(state)),
            new MenuItemViewModel("Add", Command("Add", _ => AddAsync(node)),
                                  FileMenuRules.CanAdd(state) ? null : "Only files the depot does not know can be added.",
                                  FileMenuRules.CanAdd(state)),
            new MenuItemViewModel("Delete", Command("Delete", _ => DeleteAsync(node)),
                                  FileMenuRules.CanDelete(state) ? null : "Only synced files can be deleted.",
                                  FileMenuRules.CanDelete(state)),
            new MenuItemViewModel("Rename/Move...", Command("Rename or move", _ => MoveAsync(node)),
                                  FileMenuRules.CanMove(node) ? null : "Only depot files can be moved.",
                                  FileMenuRules.CanMove(node)),
            new MenuItemViewModel("Revert", Command("Revert", _ => RevertAsync(node)),
                                  FileMenuRules.CanRevert(state) ? null : "Only opened files can be reverted.",
                                  FileMenuRules.CanRevert(state)),
            MenuItemViewModel.Separator(),
            new MenuItemViewModel("Get Latest", Command("Get Latest", _ => GetLatestAsync(node)),
                                  FileMenuRules.CanGetLatest(state) ? null : "This file is not in the depot.",
                                  FileMenuRules.CanGetLatest(state)),
            new MenuItemViewModel("Get Revision...", Command("Get revision", _ => GetRevisionAsync(node)),
                                  FileMenuRules.CanGetRevision(state) ? null : "This file is not in the depot.",
                                  FileMenuRules.CanGetRevision(state)),
            new MenuItemViewModel("Diff Against Have", Command("Diff", _ => DiffAgainstHaveAsync(node)),
                                  FileMenuRules.CanDiffAgainstHave(state) ? null : "This file has no have revision.",
                                  FileMenuRules.CanDiffAgainstHave(state)),
            MenuItemViewModel.Separator(),
            .. LocationItems(node),
        ];
    }

    private List<MenuItemViewModel> FolderMenu(ExplorerNodeViewModel node)
    {
        return
        [
            new MenuItemViewModel("History", Command("Folder history", _ => OpenFolderHistoryAsync(node))),
            new MenuItemViewModel("Get Latest (this folder)", Command("Get Latest", _ => GetLatestAsync(node)),
                                  isEnabled: node.IsFolder),
            new MenuItemViewModel("Reconcile Offline Work...", Command("Reconcile", _ => ReconcileAsync(node)),
                                  isEnabled: node.IsFolder),
            MenuItemViewModel.Separator(),
            .. LocationItems(node),
        ];
    }

    private MenuItemViewModel[] LocationItems(ExplorerNodeViewModel node) =>
    [
        new MenuItemViewModel($"Show in {OtherTreeName} Tree", Command("Show in tree", _ => RevealInOtherTreeAsync(node)),
                              isEnabled: IsDepotMode || node.DepotPath is not null),
        new MenuItemViewModel("Show in OS File Manager", Command("Show in file manager", _ => RevealInFileManagerAsync(node)),
                              isEnabled: node.LocalPath is not null),
        new MenuItemViewModel("Copy Depot Path", Command("Copy depot path", _ => CopyAsync(node.DepotPath)),
                              isEnabled: FileMenuRules.CanCopyDepotPath(node)),
        new MenuItemViewModel("Copy Local Path", Command("Copy local path", _ => CopyAsync(node.LocalPath)),
                              isEnabled: FileMenuRules.CanCopyLocalPath(node)),
    ];

    private void OnActivated(object? sender, FlatTreeActivatedEventArgs<ExplorerNodeViewModel> e) =>
        OpenNode(e.Node, e.Pin);

    private void OpenNode(ExplorerNodeViewModel node, bool pin)
    {
        if (node.IsFolder)
        {
            _documents.Open(_documentFactory.CreateFolderHistory(node), pin);
        }
        else
        {
            OpenFileDocument(node, pin);
        }
    }

    private Task OpenFolderHistoryAsync(ExplorerNodeViewModel node)
    {
        _documents.Open(_documentFactory.CreateFolderHistory(node), pin: true);
        return Task.CompletedTask;
    }

    private Task OpenFileHistoryAsync(ExplorerNodeViewModel node)
    {
        OpenFileDocument(node, pin: true);
        return Task.CompletedTask;
    }

    private void OpenFileDocument(ExplorerNodeViewModel node, bool pin)
    {
        _documents.Open(_documentFactory.CreateFile(node, IsWorkspaceMode), pin);
        _activeFilePath = node.ClientPath;
    }

    private Task DiffAgainstHaveAsync(ExplorerNodeViewModel node)
    {
        if (node.State is null)
        {
            return Task.CompletedTask;
        }

        _documents.Open(_documentFactory.CreateHaveDiff(node), pin: true);
        return Task.CompletedTask;
    }

    private async Task EditAsync(ExplorerNodeViewModel node)
    {
        if (await PickChangelistAsync() is not { } change || RequireContext() is not { } ctx)
        {
            return;
        }

        var path = node.DepotPath ?? node.ClientPath;
        await RunOperationAsync($"Checking out {node.Name}", OperationLane.Write,
                                op => _actions.EditAsync(ctx, change, [path], op.CancellationToken));
    }

    private async Task AddAsync(ExplorerNodeViewModel node)
    {
        if (node.LocalPath is not { } localPath || await PickChangelistAsync() is not { } change || RequireContext() is not { } ctx)
        {
            return;
        }

        await RunOperationAsync($"Adding {node.Name}", OperationLane.Write,
                                op => _actions.AddAsync(ctx, change, [localPath], op.CancellationToken));
        await RefreshParentAsync(node);
    }

    private async Task DeleteAsync(ExplorerNodeViewModel node)
    {
        if (await PickChangelistAsync() is not { } change || RequireContext() is not { } ctx)
        {
            return;
        }

        var path = node.DepotPath ?? node.ClientPath;
        await RunOperationAsync($"Deleting {node.Name}", OperationLane.Write,
                                op => _actions.DeleteAsync(ctx, change, [path], op.CancellationToken));
    }

    private async Task MoveAsync(ExplorerNodeViewModel node)
    {
        if (node.State is null || RequireContext() is not { } ctx)
        {
            return;
        }

        var request = await _dialogs.ShowAsync<string>(new MoveFileDialogViewModel(node.Name, node.ClientPath));
        if (string.IsNullOrWhiteSpace(request) || await PickChangelistAsync() is not { } change)
        {
            return;
        }

        var from = node.DepotPath ?? node.ClientPath;
        await RunOperationAsync($"Moving {node.Name}", OperationLane.Write, async op =>
        {
            if (!node.State.IsOpened)
            {
                await _actions.EditAsync(ctx, change, [from], op.CancellationToken);
            }

            await _actions.MoveAsync(ctx, change, from, request, op.CancellationToken);
        });
    }

    private async Task RevertAsync(ExplorerNodeViewModel node)
    {
        if (!await _dialogs.ConfirmAsync("Revert file", $"Discard the changes to {node.Name}?", "Revert", destructive: true)
            || RequireContext() is not { } ctx)
        {
            return;
        }

        var path = node.DepotPath ?? node.ClientPath;
        await RunOperationAsync($"Reverting {node.Name}", OperationLane.Write,
                                op => _actions.RevertAsync(ctx, [path], op.CancellationToken));
    }

    private async Task GetLatestAsync(ExplorerNodeViewModel node)
    {
        if (RequireContext() is not { } ctx)
        {
            return;
        }

        var spec = node.IsFolder ? node.ClientPath.TrimEnd('/') + "/..." : node.ClientPath + "#head";
        await RunOperationAsync($"Getting latest {node.Name}", OperationLane.Background,
                                op => _actions.SyncPathsAsync(ctx, [spec], null, op.CancellationToken));
    }

    private async Task GetRevisionAsync(ExplorerNodeViewModel node)
    {
        if (RequireContext() is not { } ctx)
        {
            return;
        }

        var revision = await _dialogs.ShowAsync<int>(new GetRevisionDialogViewModel(node.Name, node.State?.HeadRev));
        if (revision <= 0)
        {
            return;
        }

        await RunOperationAsync($"Getting {node.Name}#{revision}", OperationLane.Background,
                                op => _actions.SyncPathsAsync(ctx, [$"{node.ClientPath}#{revision}"], null, op.CancellationToken));
    }

    private async Task ReconcileAsync(ExplorerNodeViewModel node)
    {
        if (!node.IsFolder || RequireContext() is not { } ctx || _session.Client?.Root is not { } root
            || await PickChangelistAsync() is not { } change)
        {
            return;
        }

        var preview = await _queue.RunAsync("Looking for offline changes", OperationLane.Read,
                                            op => _reconcile.PreviewAsync(ctx, change, node.ClientPath, root, op.CancellationToken));
        if (preview.Count == 0)
        {
            _toasts.Show("No offline changes found.", ToastKind.Info);
            return;
        }

        var selected = await _dialogs.ShowAsync<IReadOnlyList<ReconcileEntry>>(
            new ReconcilePreviewDialogViewModel(node.Name, preview));
        if (selected is not { Count: > 0 })
        {
            return;
        }

        await RunOperationAsync($"Reconciling {selected.Count} files", OperationLane.Write,
                                op => _reconcile.ReconcileAsync(ctx, change, selected, op.CancellationToken));
    }

    /// <summary>Reveals a client path in the requested tree, switching mode when needed.</summary>
    public async Task RevealFromDocumentAsync(string clientPath, bool depotMode)
    {
        ExplorerTreeViewModel target = depotMode ? Depot : Workspace;
        if (!target.IsConfigured)
        {
            return;
        }

        if ((depotMode && Mode != ExplorerMode.Depot) || (!depotMode && Mode != ExplorerMode.Workspace))
        {
            await SwitchModeAsync(depotMode ? ExplorerMode.Depot : ExplorerMode.Workspace);
        }

        if (!await target.RevealPathAsync(clientPath))
        {
            _toasts.Show($"{clientPath} is not in the {(depotMode ? "depot" : "workspace")} tree.", ToastKind.Warning);
        }
    }

    private async Task RevealInOtherTreeAsync(ExplorerNodeViewModel node)
    {
        ExplorerTreeViewModel target = Mode == ExplorerMode.Depot ? Workspace : Depot;
        if (!target.IsConfigured)
        {
            return;
        }

        await SwitchModeAsync(Mode == ExplorerMode.Depot ? ExplorerMode.Workspace : ExplorerMode.Depot);
        if (!await target.RevealPathAsync(node.ClientPath))
        {
            _toasts.Show($"{node.Name} is not in the other tree.", ToastKind.Warning);
        }
    }

    private Task OpenInEditorAsync(ExplorerNodeViewModel node)
    {
        if (node.LocalPath is { } path)
        {
            _platform.OpenInEditor(path, null);
        }

        return Task.CompletedTask;
    }

    private Task RevealInFileManagerAsync(ExplorerNodeViewModel node)
    {
        if (node.LocalPath is { } path)
        {
            _platform.RevealInFileManager(path);
        }

        return Task.CompletedTask;
    }

    private async Task CopyAsync(string? text)
    {
        if (text is null)
        {
            return;
        }

        await _platform.CopyTextAsync(text);
        _toasts.Show($"Copied {text}", ToastKind.Success);
    }

    private async Task<int?> PickChangelistAsync()
    {
        if (RequireContext() is not { } ctx)
        {
            return null;
        }

        var choices = await _queue.RunAsync("Reading changelists", OperationLane.Read,
                                            op => _changelists.GetPendingSummariesAsync(ctx, op.CancellationToken));
        var picked = await _dialogs.PickChangelistAsync("Select changelist", choices, allowNew: true);
        if (picked is not { } change)
        {
            return null;
        }

        if (change != ChangelistPickerDialogViewModel.NewChange)
        {
            return change;
        }

        var description = await _dialogs.PromptTextAsync("New changelist", "Description", multiline: true);
        if (description is null)
        {
            return null;
        }

        return await _queue.RunAsync("Creating changelist", OperationLane.Write,
                                     op => _changelists.CreateAsync(ctx, description, op.CancellationToken), showInUi: true);
    }

    private async Task SwitchModeAsync(ExplorerMode mode)
    {
        Mode = mode;
        await LoadActiveAsync();
        if (_activeFilePath is { } path)
        {
            await RevealIfNeededAsync(ActiveTree, path);
        }

        UpdatePathText();
    }

    private async Task RefreshParentAsync(ExplorerNodeViewModel node)
    {
        var row = ActiveTree.Tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>()
                            .FirstOrDefault(candidate => ReferenceEquals(candidate.Node, node));
        if (row?.Parent is { } parent)
        {
            await ActiveTree.Tree.RefreshAsync(parent);
        }
    }

    private async Task RefreshWorkspaceAsync()
    {
        try
        {
            if (RequireContext() is null || _session.Client is null)
            {
                return;
            }

            var roots = await _queue.RunAsync("Refreshing workspace view", OperationLane.Read,
                                              op => Workspace.LoadRootNodesAsync(op.CancellationToken));
            Workspace.SetRoots(roots);
            await Workspace.RefreshExpandedAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "Refresh workspace view", e);
        }
    }

    private async Task LoadActiveAsync()
    {
        _rootCts?.Cancel();
        _rootCts?.Dispose();
        var cts = _rootCts = new CancellationTokenSource();
        IsLoading = true;
        LoadError = null;

        try
        {
            if (!_session.IsReady || _session.Client is null)
            {
                Depot.Clear();
                Workspace.Clear();
                return;
            }

            var tree = ActiveTree;
            // Cached rows first, then the one fresh query; the reconcile keeps expansion and selection.
            if (tree is DepotTreeViewModel depot)
            {
                var cached = await _queue.RunAsync("Reading cached depot view", OperationLane.Read,
                                                   op => depot.LoadCachedRootNodesAsync(op.CancellationToken), cts.Token);
                if (cts == _rootCts && cached is { Count: > 0 })
                {
                    depot.SetRoots(cached);
                }
            }

            var roots = await _queue.RunAsync($"Loading {Mode} view", OperationLane.Read,
                                              op => tree.LoadRootNodesAsync(op.CancellationToken), cts.Token);
            if (cts == _rootCts)
            {
                tree.SetRoots(roots);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (cts == _rootCts)
            {
                LoadError = e.Message;
            }
        }
        finally
        {
            if (cts == _rootCts)
            {
                IsLoading = false;
            }
        }
    }

    private void OnTreePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlatTreeViewModel.SelectedRow) && sender == ActiveTree.Tree)
        {
            UpdatePathText();
        }
    }

    private void UpdatePathText()
    {
        if (_updatingPathText)
        {
            return;
        }

        _updatingPathText = true;
        try
        {
            PathText = ActiveTree.SelectedRow is FlatTreeRow<ExplorerNodeViewModel> { Node: var node }
                ? IsDepotMode
                    ? node.DepotPath ?? node.ClientPath
                    : node.LocalPath ?? node.ClientPath
                : IsDepotMode
                    ? _session.Context?.Client is { } client ? $"//{client}" : ""
                    : _session.Client?.Root ?? "";
        }
        finally
        {
            _updatingPathText = false;
        }
    }

    private static bool IsAbsoluteLocalPath(string path) =>
        path.StartsWith('/') || path.StartsWith(@"\") || path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_started)
        {
            _ = ReloadConnectionAsync();
        }
    }

    private void OnDocumentsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DocumentsViewModel.Active)
            || _documents.Active is not FileDocumentViewModel { ClientPath: { } clientPath })
        {
            return;
        }

        _activeFilePath = clientPath;
        _ = SelectInTreesAsync(clientPath);
    }

    /// <summary>Selects the open file in both trees; an unloaded tree remembers it until its first load.</summary>
    private async Task SelectInTreesAsync(string clientPath)
    {
        try
        {
            foreach (var tree in new ExplorerTreeViewModel[] { Depot, Workspace })
            {
                if (tree.IsConfigured && tree.Rows.Count > 0)
                {
                    await RevealIfNeededAsync(tree, clientPath);
                }
            }
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "Select open file", e);
        }
    }

    private static async Task RevealIfNeededAsync(ExplorerTreeViewModel tree, string clientPath)
    {
        if (tree.SelectedRow is FlatTreeRow<ExplorerNodeViewModel> { Node.ClientPath: var selected }
            && string.Equals(selected, clientPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await tree.RevealPathAsync(clientPath);
    }

    private async Task ReloadConnectionAsync()
    {
        try
        {
            _rootCts?.Cancel();
            Depot.Clear();
            Workspace.Clear();
            _activeFilePath = null;
            ApplySession();
            await LoadActiveAsync();
            UpdatePathText();
        }
        catch (Exception e)
        {
            Log.ReloadFailed(_logger, e);
        }
    }

    private void ApplySession()
    {
        var context = _session.Context;
        var root = _session.Client?.Root;
        var mapper = _session.Mapper;
        Depot.SetWorkspace(context, root, mapper);
        Workspace.SetWorkspace(context, root, mapper);
    }

    private void OnChanged(object? sender, ChangeScope scope)
    {
        switch (scope)
        {
            case ChangeScope.Files files when files.DepotPaths.Count > 0:
                _dispatcher.Post(() => ScheduleRefresh(files.DepotPaths, refreshAll: false));
                break;
            case ChangeScope.Have:
                _dispatcher.Post(() => ScheduleRefresh([], refreshAll: true));
                break;
        }
    }

    private void ScheduleRefresh(IReadOnlyList<string> depotPaths, bool refreshAll)
    {
        if (!_started)
        {
            return;
        }

        _changedPaths.UnionWith(depotPaths);
        _refreshAll |= refreshAll;
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        var cts = _refreshCts = new CancellationTokenSource();
        _ = RefreshAfterDelayAsync(cts);
    }

    private async Task RefreshAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(RefreshDelay, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts != _refreshCts || !_session.IsReady)
        {
            return;
        }

        var refreshAll = _refreshAll;
        var paths = _changedPaths.ToList();
        _refreshAll = false;
        _changedPaths.Clear();
        try
        {
            if (refreshAll)
            {
                await ActiveTree.RefreshExpandedAsync();
            }
            else if (paths.Count > 0)
            {
                await ActiveTree.RefreshPathsAsync(paths, CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "Refresh explorer", e);
        }
    }

    private P4Context? RequireContext() => _session.Context;

    private IReadOnlyList<string>? DepotPaths(ExplorerNodeViewModel node) =>
        node.DepotPath is { } depotPath ? [depotPath] : null;

    private IReadOnlyList<string>? LocalPaths(ExplorerNodeViewModel node) =>
        node.LocalPath is { } localPath ? [localPath] : null;

    private AsyncRelayCommand Command(string title, Func<CancellationToken, Task> action) =>
        new(ct => GuardAsync(title, () => action(ct)));

    private Task RunOperationAsync(string title, OperationLane lane, Func<OperationContext, Task> body) =>
        _queue.RunAsync(title, lane, async op =>
        {
            await body(op);
            return true;
        }, showInUi: true);

    private async Task GuardAsync(string title, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, title, e);
            await _dialogs.ShowErrorAsync(title, e.Message);
        }
    }

    private static ExplorerMode ParseMode(string? mode) =>
        Enum.TryParse<ExplorerMode>(mode, ignoreCase: true, out var parsed) ? parsed : ExplorerMode.Depot;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Explorer action {Action} failed")]
        public static partial void ActionFailed(ILogger logger, string action, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Reloading the explorer after a connection change failed")]
        public static partial void ReloadFailed(ILogger logger, Exception exception);
    }
}
