using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Cache;
using Workspace.Core.Diff;
using Workspace.Core.Extensions;
using Workspace.Core.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Operations;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.Submitted;
using Workspace.ViewModels.CodeReview;
using Workspace.ViewModels.Toasts;
using Workspace.ViewModels.TopBar;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>A <see cref="SessionViewModel"/> over fake services. Settings writes update the monitors, like the real file.</summary>
internal sealed class SessionHarness : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "vm-" + Guid.NewGuid().ToString("N")[..12]);

    public SessionHarness(ConnectionsState? connections = null)
    {
        Connections = new TestOptionsMonitor<ConnectionsState>(connections ?? new ConnectionsState());
        Settings.Written += (section, value) =>
        {
            if (value is ConnectionsState state)
            {
                Connections.CurrentValue = state;
            }
        };
        Toasts = new ToastsViewModel(new ImmediateDispatcher(), new ManualTimeProvider());
        Notifier.Changed += (_, scope) => Published.Add(scope);
        var queue = Queue;
        Paths = AppPaths.Create(_dataRoot);
        Session = new SessionViewModel(Connection, Workspaces, queue, Notifier,
                                       new CacheDatabase(Paths, NullLogger<CacheDatabase>.Instance),
                                       Connections, Settings, Dialogs, Toasts,
                                       () => new ConnectionDialogViewModel(Connection, queue, Connections, Settings),
                                       NullLogger<SessionViewModel>.Instance);
    }

    public OperationQueue Queue { get; } = new(TimeProvider.System, NullLogger<OperationQueue>.Instance);

    public AppPaths Paths { get; }

    public P4CommandLogSink Log { get; } = new(TimeProvider.System);

    public FakePlatformService Platform { get; } = new();

    public FakeConnectionService Connection { get; } = new();

    public FakeWorkspaceService Workspaces { get; } = new();

    public FakeFileStatusService FileStatus { get; } = new();

    public FakeLocalTreeService LocalTree { get; } = new();

    public FakeFileActionsService FileActions { get; } = new();

    public FakeReconcileService Reconcile { get; } = new();

    public FakeChangelistService Changelists { get; } = new();

    public FakeHistoryService History { get; } = new();

    public FakeContentService Content { get; } = new();

    public FakeShelfMatchService ShelfMatches { get; } = new();

    public FakeResolveService Resolve { get; } = new();

    public FakeCodeReviewService CodeReviewService { get; } = new();

    public FakeSyncService Sync { get; } = new();

    private CodeReviewActions? _codeReview;

    public CodeReviewActions CodeReview => _codeReview ??= new CodeReviewActions(
        Session, CodeReviewService, Changelists, Queue, Dialogs, Toasts, Platform, new ImmediateDispatcher(),
        NullLogger<CodeReviewActions>.Instance);

    public TestOptionsMonitor<UiState> UiState { get; } = new(new UiState());

    public TestOptionsMonitor<P4Options> P4Options { get; } = new(new P4Options());

    public TestOptionsMonitor<UiOptions> UiOptions { get; } = new(new UiOptions());

    public FakeVersionProbe VersionProbe { get; } = new();

    public ChangeNotifier Notifier { get; } = new(NullLogger<ChangeNotifier>.Instance);

    public List<ChangeScope> Published { get; } = [];

    public TestOptionsMonitor<ConnectionsState> Connections { get; }

    public RecordingSettingsWriter Settings { get; } = new();

    public ScriptedDialogService Dialogs { get; } = new();

    public ToastsViewModel Toasts { get; }

    public SessionViewModel Session { get; }

    /// <summary>Tools from <see cref="AppPaths.ExtensionsDirectory"/> only; the user's P4V tools file is ignored.</summary>
    public ActionOverrideRegistry Overrides { get; } = new();

    public ToolMenuBuilder CreateTools()
    {
        var loader = new ExtensionLoader(Paths, NullLogger<ExtensionLoader>.Instance) { FindP4VToolsFile = () => null };
        var runner = new ExtensionToolRunner(Queue, Log, Notifier, new TestOptionsMonitor<P4Options>(new P4Options()), TimeProvider.System,
                                             NullLogger<ExtensionToolRunner>.Instance);
        return new ToolMenuBuilder(loader, runner, Session, Queue, Toasts, Platform, Overrides,
                                   NullLogger<ToolMenuBuilder>.Instance);
    }

    public ConnectionPickerViewModel CreateConnectionPicker() =>
        new(Session, Connections, new ImmediateDispatcher(), Dialogs,
            () => new ManageConnectionsDialogViewModel(Connections, Settings, Session, NullLogger<ManageConnectionsDialogViewModel>.Instance));

    public TestOptionsMonitor<PickerState> Pickers { get; } = new(new PickerState());

    public SyncActions CreateSyncActions() =>
        new(Session, Sync, Queue, Dialogs, Toasts, NullLogger<SyncActions>.Instance);

    public TopBarViewModel CreateTopBar(ToolMenuBuilder? tools = null, DocumentsViewModel? documents = null)
    {
        documents ??= new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        tools ??= CreateTools();
        return new(Session, CreateConnectionPicker(), Workspaces, Changelists, Queue, Dialogs, documents,
                   CreateDocumentFactory(documents, tools: tools), tools, CreateSyncActions(), Platform, Pickers,
                   Settings, CreateSettingsDialog, NullLogger<TopBarViewModel>.Instance);
    }

    public SettingsDialogViewModel CreateSettingsDialog() =>
        new(P4Options, UiOptions, Settings, VersionProbe, NullLogger<SettingsDialogViewModel>.Instance);

    public StatusBarViewModel CreateStatusBar() => new(
        Session, new OperationsViewModel(Queue, new ImmediateDispatcher(), TimeProvider.System), CreateSyncActions(), Sync,
        Queue, Notifier, new ImmediateDispatcher(), NullLogger<StatusBarViewModel>.Instance);

    public ExplorerNavigationService Navigation { get; } = new();

    public ExplorerViewModel CreateExplorer(
        UiState? state = null, DocumentsViewModel? documents = null, ToolMenuBuilder? tools = null) =>
        new(Session,
            new DepotTreeViewModel(FileStatus),
            new WorkspaceTreeViewModel(LocalTree),
            FileActions,
            Reconcile,
            Changelists,
            Queue,
            Dialogs,
            Platform,
            Toasts,
            documents ?? new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance),
            CreateDocumentFactory(documents, state),
            tools ?? CreateTools(),
            Notifier,
            new ImmediateDispatcher(),
            Navigation,
            new TestOptionsMonitor<UiState>(state ?? new UiState()),
            NullLogger<ExplorerViewModel>.Instance);

    public ChangelistActions CreateActions(ToolMenuBuilder? tools = null) =>
        new(Session, Changelists, Queue, Dialogs, Toasts, tools ?? CreateTools(),
            Overrides, Resolve, NullLogger<ChangelistActions>.Instance);

    public DocumentFactory CreateDocumentFactory(
        DocumentsViewModel? documents = null, UiState? state = null, ToolMenuBuilder? tools = null)
    {
        tools ??= CreateTools();
        return new(Session,
            History,
            Content,
            Changelists,
            ShelfMatches,
            Resolve,
            new DiffService(),
            Queue,
            documents ?? new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance),
            Platform,
            Toasts,
            Dialogs,
            CreateActions(tools),
            tools,
            CodeReview,
            Navigation,
            state is null ? UiState : new TestOptionsMonitor<UiState>(state),
            P4Options,
            Settings,
            TimeProvider.System,
            NullLogger<FolderHistoryDocumentViewModel>.Instance,
            NullLogger<FileDocumentViewModel>.Instance,
            NullLogger<PendingChangelistDocumentViewModel>.Instance,
            NullLogger<DiffDocumentViewModel>.Instance,
            NullLogger<SubmittedChangelistDocumentViewModel>.Instance,
            NullLogger<MergeDocumentViewModel>.Instance);
    }

    public PendingPanelViewModel CreatePendingPanel(
        DocumentsViewModel? documents = null,
        TimeProvider? time = null,
        TestOptionsMonitor<P4Options>? options = null,
        UiState? state = null,
        ToolMenuBuilder? tools = null)
    {
        documents ??= new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        tools ??= CreateTools();
        var factory = CreateDocumentFactory(documents, state, tools);
        return new PendingPanelViewModel(
            Changelists,
            Session,
            Queue,
            Notifier,
            Dialogs,
            Toasts,
            Platform,
            new ImmediateDispatcher(),
            factory,
            documents,
            CreateActions(tools),
            tools,
            CodeReview,
            options ?? P4Options,
            time ?? TimeProvider.System,
            NullLogger<PendingPanelViewModel>.Instance);
    }

    public SubmittedPanelViewModel CreateSubmittedPanel(
        DocumentsViewModel? documents = null, UiState? state = null, ToolMenuBuilder? tools = null)
    {
        documents ??= new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        tools ??= CreateTools();
        return new SubmittedPanelViewModel(
            Changelists, Session, Queue, Notifier, new ImmediateDispatcher(), documents,
            CreateDocumentFactory(documents, state, tools), tools,
            NullLogger<SubmittedPanelViewModel>.Instance);
    }

    public static ConnectionProfile Profile(string? lastClient = FakeConnectionService.ExistingClient) => new()
    {
        Id = "p1",
        Port = "ssl:perforce:1666",
        User = "bob",
        LastClient = lastClient,
    };

    public static ConnectionsState Saved(ConnectionProfile profile) => new() { Profiles = [profile], LastConnectionId = profile.Id };

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}
