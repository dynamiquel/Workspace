using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Trees;

public sealed class WorkspaceTreeViewModelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeLocalTreeService _local = new();

    [Fact]
    public async Task LoadRoots_PassesTheLocalOnlyToggle_AndExpandsChildFolders()
    {
        _local.Children = (dir, _) => dir == "//bob-dev"
            ? [Folder("Source", "//bob-dev/Source")]
            : [File("a.cpp", "//bob-dev/Source/a.cpp")];
        var tree = CreateTree();
        tree.SetShowLocalOnly(true);

        tree.SetRoots(await tree.LoadRootNodesAsync(Ct));
        var source = tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().Single();
        await tree.Tree.ExpandAsync(source);

        Assert.Equal(["//bob-dev/Source", "//bob-dev/Source/a.cpp"],
                     tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().Select(row => row.Node.ClientPath));
        Assert.All(_local.Requests, request => Assert.True(request.ShowLocalOnly));
    }

    [Fact]
    public async Task RefreshPaths_ReloadsTheExpandedFolder()
    {
        _local.Children = (dir, _) => dir == "//bob-dev"
            ? [Folder("Source", "//bob-dev/Source")]
            : [File("a.cpp", "//bob-dev/Source/a.cpp")];
        var tree = CreateTree();
        tree.SetRoots(await tree.LoadRootNodesAsync(Ct));
        await tree.Tree.ExpandAsync(tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().Single());
        _local.Children = (dir, _) => dir == "//bob-dev" ? [Folder("Source", "//bob-dev/Source")] : [];

        await tree.RefreshPathsAsync(["//stream/dev/Source/a.cpp"], Ct);

        Assert.Single(tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>(), row => row.Node.Name == "Source");
        Assert.Equal(2, _local.Requests.Count(request => request.Dir == "//bob-dev/Source"));
    }

    private WorkspaceTreeViewModel CreateTree()
    {
        var tree = new WorkspaceTreeViewModel(_local);
        tree.SetWorkspace(new P4Context("ssl:perforce:1666", "bob", "bob-dev", null), "/ws/bob-dev", Mapper);
        return tree;
    }

    private static ClientViewMapper Mapper => new("bob-dev", ["//stream/dev/... //bob-dev/..."], caseSensitive: true);

    private static DepotEntry Folder(string name, string clientPath) =>
        new(DepotEntryKind.Folder, name, clientPath, null);

    private static DepotEntry File(string name, string clientPath) =>
        new(DepotEntryKind.File, name, clientPath, null);
}
