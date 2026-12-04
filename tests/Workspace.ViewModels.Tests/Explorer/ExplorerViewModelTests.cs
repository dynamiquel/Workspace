using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Explorer;

public sealed class ExplorerViewModelTests : IDisposable
{
    private readonly SessionHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task FileMenu_DisablesWhatTheStateDoesNotAllow_AndCopiesTheDepotPath()
    {
        _harness.FileStatus.Entries =
        [
            Folder("Source", "//stream/dev/Source", "//bob-dev/Source"),
            File("A.cpp", "//stream/dev/A.cpp", "//bob-dev/A.cpp", State("edit")),
        ];
        var explorer = await CreateExplorerAsync();
        var row = Row(explorer, "//bob-dev/A.cpp");

        var menu = explorer.BuildContextMenu(row);
        var checkOut = Assert.Single(menu, item => item.Header == "Check Out");
        Assert.False(checkOut.IsEnabled);
        Assert.NotNull(checkOut.ToolTip);
        Assert.True(Assert.Single(menu, item => item.Header == "Revert").IsEnabled);
        Assert.True(Assert.Single(menu, item => item.Header == "Get Latest").IsEnabled);
        Assert.False(Assert.Single(menu, item => item.Header == "Add").IsEnabled);

        Assert.Single(menu, item => item.Header == "Copy Depot Path").Command!.Execute(null);

        await Wait.UntilAsync(() => _harness.Platform.Copied.Count == 1);
        Assert.Equal("//stream/dev/A.cpp", _harness.Platform.Copied[0]);
    }

    [Fact]
    public async Task CheckOut_AsksForAChangelist_AndRunsInTheWriteLane()
    {
        _harness.FileStatus.Entries = [File("A.cpp", "//stream/dev/A.cpp", "//bob-dev/A.cpp", State())];
        _harness.Dialogs.ChangelistPick = 7;
        var explorer = await CreateExplorerAsync();
        var menu = explorer.BuildContextMenu(Row(explorer, "//bob-dev/A.cpp"));

        Assert.Single(menu, item => item.Header == "Check Out").Command!.Execute(null);

        await Wait.UntilAsync(() => _harness.FileActions.Calls.Count == 1);
        var call = _harness.FileActions.Calls[0];
        Assert.Equal("edit", call.Action);
        Assert.Equal(7, call.Change);
        Assert.Equal(["//stream/dev/A.cpp"], call.Paths);
    }

    [Fact]
    public async Task NewChangelist_PromptsAndUsesTheCreatedNumber()
    {
        _harness.FileStatus.Entries = [File("A.cpp", "//stream/dev/A.cpp", "//bob-dev/A.cpp", State())];
        _harness.Dialogs.ChangelistPick = ChangelistPickerDialogViewModel.NewChange;
        _harness.Dialogs.PromptText = "New work";
        var explorer = await CreateExplorerAsync();

        Assert.Single(explorer.BuildContextMenu(Row(explorer, "//bob-dev/A.cpp")), item => item.Header == "Check Out")
               .Command!.Execute(null);

        await Wait.UntilAsync(() => _harness.FileActions.Calls.Count == 1);
        Assert.Equal(["New work"], _harness.Changelists.CreatedDescriptions);
        Assert.True(_harness.Dialogs.Prompts.Single().Multiline);
        Assert.Equal(101, _harness.FileActions.Calls[0].Change);
    }

    [Fact]
    public async Task ShowLocalOnlyFiles_UpdatesTheWorkspaceTree()
    {
        var explorer = await CreateExplorerAsync();

        explorer.ShowLocalOnlyFiles = true;

        Assert.True(explorer.Workspace.ShowLocalOnly);
    }

    [Fact]
    public async Task FilesScope_RefreshesTheExpandedContainingFolderAfterTheDebounce()
    {
        _harness.FileStatus.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        _harness.FileStatus.EntriesByDir["//bob-dev/Source"] =
        [
            File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", SourceFileState()),
        ];
        var explorer = await CreateExplorerAsync();
        await explorer.Depot.Tree.ExpandAsync(Row(explorer, "//bob-dev/Source"));
        var before = _harness.FileStatus.Dirs.Count(dir => dir == "//bob-dev/Source");

        _harness.Notifier.Publish(new ChangeScope.Files(["//stream/dev/Source/A.cpp"]));

        await Wait.UntilAsync(() => _harness.FileStatus.Dirs.Count(dir => dir == "//bob-dev/Source") == before + 1);
    }

    [Fact]
    public async Task ShowInOtherTree_SwitchesMode_AndRevealsTheClientPath()
    {
        _harness.FileStatus.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        _harness.LocalTree.Children = (dir, _) => dir == "//bob-dev"
            ? [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")]
            : [];
        var explorer = await CreateExplorerAsync();
        var menu = explorer.BuildContextMenu(Row(explorer, "//bob-dev/Source"));

        Assert.Single(menu, item => item.Header == "Show in Workspace Tree").Command!.Execute(null);

        await Wait.UntilAsync(() => explorer.IsWorkspaceMode);
        await Wait.UntilAsync(() => explorer.Workspace.Tree.SelectedRow is FlatTreeRow<ExplorerNodeViewModel> { Node.Name: "Source" });
        Assert.Equal("Source", ((FlatTreeRow<ExplorerNodeViewModel>)explorer.Workspace.Tree.SelectedRow!).Node.Name);
    }

    [Fact]
    public async Task PathBox_DepotRelativeAndAbsolutePaths_SelectTheTarget()
    {
        _harness.FileStatus.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        _harness.FileStatus.EntriesByDir["//bob-dev/Source"] =
        [
            File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", SourceFileState()),
        ];
        _harness.LocalTree.Children = (dir, _) => dir switch
        {
            "//bob-dev" => [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")],
            "//bob-dev/Source" => [File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", SourceFileState())],
            _ => [],
        };
        var explorer = await CreateExplorerAsync();
        const string clientPath = "//bob-dev/Source/A.cpp";
        const string depotPath = "//stream/dev/Source/A.cpp";
        const string localPath = "/ws/bob-dev/Source/A.cpp";

        explorer.PathText = depotPath;
        await explorer.GoToPathCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => explorer.IsDepotMode && SelectedPath(explorer) == clientPath);
        Assert.Equal(depotPath, explorer.PathText);

        explorer.PathText = "Source/A.cpp";
        await explorer.GoToPathCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => explorer.IsWorkspaceMode && SelectedPath(explorer) == clientPath);
        Assert.Equal(localPath, explorer.PathText);

        explorer.PathText = localPath;
        await explorer.GoToPathCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => explorer.IsWorkspaceMode && SelectedPath(explorer) == clientPath);
    }

    [Fact]
    public async Task ConnectionChange_RebuildsTheActiveTree()
    {
        _harness.FileStatus.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        var explorer = await CreateExplorerAsync();
        Assert.Single(explorer.Depot.Tree.Rows);

        _harness.FileStatus.Entries = [];
        await _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);

        await Wait.UntilAsync(() => explorer.Depot.Tree.Rows.Count == 0);
    }

    [Fact]
    public async Task OpeningFileInDepot_SelectsTheSameFileWhenSwitchingToWorkspace()
    {
        _harness.FileStatus.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        _harness.FileStatus.EntriesByDir["//bob-dev/Source"] =
        [
            File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", SourceFileState()),
        ];
        _harness.LocalTree.Children = (dir, _) => dir switch
        {
            "//bob-dev" => [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")],
            "//bob-dev/Source" => [File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", SourceFileState())],
            _ => [],
        };
        var explorer = await CreateExplorerAsync();
        await explorer.Depot.Tree.ExpandAsync(Row(explorer, "//bob-dev/Source"));
        var fileRow = explorer.Depot.Tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>()
                              .Single(row => row.Node.ClientPath == "//bob-dev/Source/A.cpp");

        explorer.Depot.Tree.Activate(fileRow, pin: false);
        explorer.SetModeCommand.Execute(ExplorerMode.Workspace);

        await Wait.UntilAsync(() => explorer.IsWorkspaceMode);
        await Wait.UntilAsync(() => explorer.Workspace.Tree.SelectedRow is FlatTreeRow<ExplorerNodeViewModel>
        {
            Node.ClientPath: "//bob-dev/Source/A.cpp",
        });
    }

    private async Task<ExplorerViewModel> CreateExplorerAsync()
    {
        await _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var explorer = _harness.CreateExplorer();
        await explorer.LoadAsync();
        return explorer;
    }

    private static string? SelectedPath(ExplorerViewModel explorer) =>
        (explorer.ActiveTree.SelectedRow as FlatTreeRow<ExplorerNodeViewModel>)?.Node.ClientPath;

    private static FlatTreeRow<ExplorerNodeViewModel> Row(ExplorerViewModel explorer, string clientPath) =>
        explorer.Depot.Tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>()
               .Single(row => row.Node.ClientPath == clientPath);

    private static DepotEntry Folder(string name, string depotPath, string clientPath) =>
        new(DepotEntryKind.Folder, name, clientPath, null) { DepotPath = depotPath };

    private static DepotEntry File(string name, string depotPath, string clientPath, FileState? state) =>
        new(DepotEntryKind.File, name, clientPath, state) { DepotPath = depotPath };

    private static FileState State(string? openAction = null) =>
        new("//stream/dev/A.cpp", "//bob-dev/A.cpp", "/ws/bob-dev/A.cpp", 1, 1, "add", "text", 1,
            openAction, openAction is null ? null : 0, "text", false, false, false, [], null);

    private static FileState SourceFileState() =>
        new("//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/bob-dev/Source/A.cpp", 1, 1, "add", "text", 1,
            null, null, "text", false, false, false, [], null);
}
