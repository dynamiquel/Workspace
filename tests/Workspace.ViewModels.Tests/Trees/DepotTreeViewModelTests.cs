using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Trees;

public sealed class DepotTreeViewModelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeFileStatusService _status = new();

    [Fact]
    public async Task LoadRoots_Expand_AndRefreshPaths_UseTheClientView()
    {
        var source = Folder("Source", "//stream/dev/Source", "//bob-dev/Source");
        _status.Entries = [source, File("readme.txt", "//stream/dev/readme.txt", "//bob-dev/readme.txt", null)];
        _status.EntriesByDir["//bob-dev/Source"] =
        [
            Folder("Sub", "//stream/dev/Source/Sub", "//bob-dev/Source/Sub"),
            File("A.cpp", "//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", State("//stream/dev/Source/A.cpp", "//bob-dev/Source/A.cpp", openAction: "edit")),
        ];
        var tree = CreateTree();

        var roots = await tree.LoadRootNodesAsync(Ct);
        tree.SetRoots(roots);

        Assert.Equal(["Source", "readme.txt"], roots.Select(node => node.Name));
        var sourceRow = Row(tree, "//bob-dev/Source");
        await tree.Tree.ExpandAsync(sourceRow);
        Assert.Equal(["//bob-dev/Source", "//bob-dev/Source/Sub", "//bob-dev/Source/A.cpp", "//bob-dev/readme.txt"],
                     Nodes(tree));
        Assert.Equal("edit", Assert.Single(tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>(), row => row.Node.Name == "A.cpp").Node.OpenAction);

        // A Files scope for A.cpp refreshes its containing expanded folder in place.
        _status.EntriesByDir["//bob-dev/Source"] = [Folder("Sub", "//stream/dev/Source/Sub", "//bob-dev/Source/Sub")];
        await tree.RefreshPathsAsync(["//stream/dev/Source/A.cpp"], Ct);
        Assert.Equal(["//bob-dev/Source", "//bob-dev/Source/Sub", "//bob-dev/readme.txt"], Nodes(tree));
        Assert.Equal(2, _status.Dirs.Count(dir => dir == "//bob-dev/Source"));
    }

    [Fact]
    public async Task CacheFirst_ShowsTheCachedChildrenBeforeTheFreshLoad()
    {
        _status.CachedEntries = [Folder("Cached", "//stream/dev/Cached", "//bob-dev/Cached")];
        _status.EntriesByDir["//bob-dev/Source"] = [Folder("Fresh", "//stream/dev/Fresh", "//bob-dev/Fresh")];
        _status.Entries = [Folder("Source", "//stream/dev/Source", "//bob-dev/Source")];
        var tree = CreateTree();
        tree.SetRoots(await tree.LoadRootNodesAsync(Ct));
        _status.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var expanding = tree.Tree.ExpandAsync(Row(tree, "//bob-dev/Source"));

        // The cached rows appear while the fresh query is still running, with no spinner over them.
        await Wait.UntilAsync(() => Nodes(tree).Count == 2);
        Assert.Equal(["//bob-dev/Source", "//bob-dev/Cached"], Nodes(tree));
        Assert.False(Row(tree, "//bob-dev/Source").IsLoading);

        _status.Gate.SetResult();
        await expanding;
        Assert.Equal(["//bob-dev/Source", "//bob-dev/Fresh"], Nodes(tree));
    }

    private DepotTreeViewModel CreateTree()
    {
        var tree = new DepotTreeViewModel(_status);
        tree.SetWorkspace(new P4Context("ssl:perforce:1666", "bob", "bob-dev", null), "/ws/bob-dev", Mapper);
        return tree;
    }

    private static ClientViewMapper Mapper => new("bob-dev", ["//stream/dev/... //bob-dev/..."], caseSensitive: true);

    private static FlatTreeRow<ExplorerNodeViewModel> Row(DepotTreeViewModel tree, string clientPath) =>
        tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().Single(row => row.Node.ClientPath == clientPath);

    private static List<string> Nodes(DepotTreeViewModel tree) =>
        [.. tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().Select(row => row.Node.ClientPath)];

    private static DepotEntry Folder(string name, string depotPath, string clientPath) =>
        new(DepotEntryKind.Folder, name, clientPath, null) { DepotPath = depotPath };

    private static DepotEntry File(string name, string depotPath, string clientPath, FileState? state) =>
        new(DepotEntryKind.File, name, clientPath, state) { DepotPath = depotPath };

    private static FileState State(string depotPath, string clientPath, string? openAction) =>
        new(depotPath, clientPath, null, 1, 1, "add", "text", 1, openAction, openAction is null ? null : 0, "text",
            false, false, false, [], null);
}
