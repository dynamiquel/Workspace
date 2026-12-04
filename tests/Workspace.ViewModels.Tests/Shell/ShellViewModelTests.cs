using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Settings;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Logging;
using Workspace.ViewModels.Operations;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Shell;

public sealed class ShellViewModelTests : IDisposable
{
    private readonly SessionHarness _harness = new();
    private readonly ManualTimeProvider _time = new();
    private readonly RecordingSettingsWriter _settings = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void Constructor_RestoresSavedLayoutWithoutWriting()
    {
        var shell = Create(new UiState
        {
            ActiveActivity = "pending",
            SidePanelCollapsed = true,
            SidePanelWidth = 420,
            LogPanelVisible = true,
            LogPanelHeight = 10,
            WindowX = 10,
            WindowY = 20,
            WindowWidth = 1000,
            WindowHeight = 700,
            WindowMaximized = true,
        });

        Assert.Equal(ShellActivity.Pending, shell.ActiveActivity);
        Assert.True(shell.SidePanelCollapsed);
        Assert.False(shell.IsPendingActive);
        Assert.Equal(420, shell.SidePanelWidth);
        Assert.True(shell.LogPanelVisible);
        Assert.Equal(ShellViewModel.DefaultLogPanelHeight, shell.LogPanelHeight);
        Assert.Equal(new WindowBounds(10, 20, 1000, 700, true), shell.WindowBounds);
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Empty(_settings.Writes);
    }

    [Fact]
    public void Constructor_NoSavedLayout_UsesDefaults()
    {
        var shell = Create(new UiState { ActiveActivity = "NoSuchPanel" });

        Assert.Equal(ShellActivity.Depot, shell.ActiveActivity);
        Assert.True(shell.IsExplorerActive);
        Assert.Equal(ShellViewModel.DefaultSidePanelWidth, shell.SidePanelWidth);
        Assert.Null(shell.WindowBounds);
    }

    [Fact]
    public void SelectActivity_VisibleOne_CollapsesThenReopens()
    {
        var shell = Create(new UiState());

        shell.SelectActivityCommand.Execute(ShellActivity.Depot);
        Assert.True(shell.SidePanelCollapsed);
        Assert.False(shell.IsExplorerActive);

        shell.SelectActivityCommand.Execute(ShellActivity.Depot);
        Assert.True(shell.IsExplorerActive);

        shell.SelectActivityCommand.Execute(ShellActivity.Submitted);
        Assert.True(shell.IsSubmittedActive);
        Assert.False(shell.IsExplorerActive);
    }

    [Fact]
    public void ShowActivity_AlwaysShows()
    {
        var shell = Create(new UiState { SidePanelCollapsed = true });

        shell.ShowActivityCommand.Execute(ShellActivity.Depot);
        shell.ShowActivityCommand.Execute(ShellActivity.Depot);

        Assert.True(shell.IsExplorerActive);
    }

    [Fact]
    public async Task DepotAndWorkspaceActivities_SelectTheirTree()
    {
        var shell = Create(new UiState());

        shell.ShowActivityCommand.Execute(ShellActivity.Workspace);
        await Wait.UntilAsync(() => shell.Explorer.Mode == ExplorerMode.Workspace);
        Assert.True(shell.IsWorkspaceActive);

        shell.ShowActivityCommand.Execute(ShellActivity.Depot);
        await Wait.UntilAsync(() => shell.Explorer.Mode == ExplorerMode.Depot);
        Assert.True(shell.IsDepotActive);
    }

    [Fact]
    public void ToggleLogPanel_FlipsVisibility()
    {
        var shell = Create(new UiState());

        shell.ToggleLogPanelCommand.Execute(null);

        Assert.True(shell.LogPanelVisible);
    }

    [Fact]
    public async Task LayoutChanges_AreDebouncedIntoOneWrite()
    {
        var shell = Create(new UiState { ExplorerMode = "Depot", PinnedDocumentKeys = ["cl:1"] });

        shell.SidePanelWidth = 310;
        _time.Advance(TimeSpan.FromMilliseconds(500));
        shell.SidePanelWidth = 320;
        _time.Advance(TimeSpan.FromMilliseconds(500));
        shell.SidePanelWidth = 330;
        _time.Advance(TimeSpan.FromMilliseconds(900));
        Assert.Empty(_settings.Writes);

        _time.Advance(TimeSpan.FromMilliseconds(200));

        await Wait.UntilAsync(() => !_settings.Writes.IsEmpty);
        var saved = Assert.Single(_settings.WritesOf<UiState>(UiState.SectionName));
        Assert.Equal(330, saved.SidePanelWidth);
        Assert.Equal("Depot", saved.ActiveActivity);
        Assert.Equal("Depot", saved.ExplorerMode);
        Assert.Equal(["cl:1"], saved.PinnedDocumentKeys);
    }

    [Fact]
    public async Task SaveLayoutAsync_WritesNowWithWindowBoundsAndDropsPendingWrite()
    {
        var shell = Create(new UiState());
        shell.LogPanelVisible = true;
        shell.UpdateWindowBounds(new WindowBounds(5, 6, 1200, 800, false));

        await shell.SaveLayoutAsync();
        _time.Advance(TimeSpan.FromSeconds(5));

        var saved = Assert.Single(_settings.WritesOf<UiState>(UiState.SectionName));
        Assert.True(saved.LogPanelVisible);
        Assert.Equal((5, 6, 1200.0, 800.0, false), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight, saved.WindowMaximized));
        Assert.Equal(0, _time.ActiveTimers);
    }

    [Fact]
    public async Task ExplorerModeAndLocalOnlyToggle_AreSavedWithTheLayout()
    {
        var shell = Create(new UiState());

        shell.Explorer.SetModeCommand.Execute(ExplorerMode.Workspace);
        shell.Explorer.ShowLocalOnlyFiles = true;
        _time.Advance(TimeSpan.FromSeconds(2));

        await Wait.UntilAsync(() => !_settings.Writes.IsEmpty);
        var saved = Assert.Single(_settings.WritesOf<UiState>(UiState.SectionName));
        Assert.Equal("Workspace", saved.ExplorerMode);
        Assert.True(saved.ShowLocalOnlyFiles);
    }

    [Fact]
    public async Task ToolWithShowOutput_ShowsTheLogPanel()
    {
        WriteExtension(_harness.Paths.ExtensionsDirectory, "watch", """
            { "id": "watch", "tools": [ { "id": "w", "label": "Watch", "exe": "no-such-exe-workspace", "showOutput": true } ] }
            """);
        var tools = _harness.CreateTools();
        var shell = Create(new UiState(), tools);
        await tools.LoadAsync();
        await _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);

        var group = Assert.Single(shell.TopBar.ToolItems, i => i.Header == "watch");
        var item = Assert.Single(group.Children, i => i.Header == "Watch");
        item.Command!.Execute(null);

        Assert.True(shell.LogPanelVisible);
        await Wait.UntilAsync(() => _harness.Toasts.Items.Count > 0);
    }

    [Fact]
    public void Dispose_ClosesDocuments()
    {
        var shell = Create(new UiState());
        var document = new FakeDocument("file://a");
        shell.Documents.Open(document, pin: true);

        shell.Dispose();

        Assert.True(document.IsDisposed);
    }

    private static void WriteExtension(string extensionsDirectory, string name, string json)
    {
        var folder = Directory.CreateDirectory(Path.Combine(extensionsDirectory, name));
        File.WriteAllText(Path.Combine(folder.FullName, "extension.json"), json);
    }

    private ShellViewModel Create(UiState state, ToolMenuBuilder? tools = null)
    {
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        tools ??= _harness.CreateTools();
        var explorer = _harness.CreateExplorer(state, documents, tools);
        var statusBar = _harness.CreateStatusBar();
        var log = new LogViewModel(_harness.Log, new ImmediateDispatcher(), _harness.Platform, new ManualTimeProvider());
        var pending = _harness.CreatePendingPanel(documents, _time, state: state);
        var submitted = _harness.CreateSubmittedPanel(documents, state, tools);
        return new(documents, _harness.CreateTopBar(tools, documents), statusBar, log, explorer, pending, submitted, tools,
                   _harness.Session, _harness.Toasts, new TestOptionsMonitor<UiState>(state), _settings, _time,
                   NullLogger<ShellViewModel>.Instance);
    }
}
