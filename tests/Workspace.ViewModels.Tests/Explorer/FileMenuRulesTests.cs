using Workspace.Core.Models;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Explorer;

public sealed class FileMenuRulesTests
{
    [Theory]
    [InlineData(1, null, "add", true)]
    [InlineData(1, 1, "add", false)]
    [InlineData(null, 1, "add", false)]
    [InlineData(1, 0, "edit", false)]
    [InlineData(1, null, "delete", false)]
    [InlineData(1, null, "move/delete", false)]
    public void CanCheckOut_NeedsASyncedClosedFileAtHead(int? have, int? openChange, string headAction, bool expected) =>
        Assert.Equal(expected, FileMenuRules.CanCheckOut(State(have: have, openChange: openChange, headAction: headAction)));

    [Fact]
    public void CanAdd_OnlyForFilesTheDepotDoesNotKnow()
    {
        Assert.True(FileMenuRules.CanAdd(null));
        Assert.False(FileMenuRules.CanAdd(State()));
    }

    [Theory]
    [InlineData(1, null, true)]
    [InlineData(null, null, false)]
    [InlineData(1, "delete", false)]
    [InlineData(1, "move/delete", false)]
    public void CanDelete_NeedsASyncedFileNotAlreadyDeleted(int? have, string? openAction, bool expected) =>
        Assert.Equal(expected, FileMenuRules.CanDelete(State(have: have, openAction: openAction)));

    [Fact]
    public void CanRevert_OnlyOpenedFiles()
    {
        Assert.True(FileMenuRules.CanRevert(State(openAction: "edit")));
        Assert.False(FileMenuRules.CanRevert(State()));
        Assert.False(FileMenuRules.CanRevert(null));
    }

    [Fact]
    public void CanGetLatestAndDiff_FollowTheRevisions()
    {
        Assert.True(FileMenuRules.CanGetLatest(State(have: null, head: 3)));
        Assert.False(FileMenuRules.CanGetLatest(State(have: null, head: null)));
        Assert.True(FileMenuRules.CanGetRevision(State(head: 3)));
        Assert.True(FileMenuRules.CanDiffAgainstHave(State(have: 2)));
        Assert.False(FileMenuRules.CanDiffAgainstHave(State(have: null)));
    }

    [Fact]
    public void CanMove_NeedsADepotFileWithALocalCopy()
    {
        Assert.True(FileMenuRules.CanMove(Node(State(), localPath: "/ws/a.cpp")));
        Assert.False(FileMenuRules.CanMove(Node(State(localPath: null), localPath: null)));
        Assert.False(FileMenuRules.CanMove(Node(null, localPath: "/ws/a.cpp")));
        Assert.False(FileMenuRules.CanMove(FolderNode()));
    }

    [Fact]
    public void CopyRules_NeedThePath()
    {
        Assert.True(FileMenuRules.CanCopyDepotPath(Node(State(), localPath: "/ws/a.cpp")));
        Assert.False(FileMenuRules.CanCopyDepotPath(Node(null, localPath: "/ws/a.cpp")));
        Assert.True(FileMenuRules.CanCopyLocalPath(Node(State(), localPath: "/ws/a.cpp")));
        Assert.False(FileMenuRules.CanCopyLocalPath(Node(State(localPath: null), localPath: null)));
    }

    [Fact]
    public void Status_PrioritizesResolveThenLockThenOutdatedThenTheAction()
    {
        Assert.Equal(ExplorerFileStatus.NeedsResolve,
                     Node(State(openAction: "edit", unresolved: true, locked: true, have: 1, head: 2), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.LockedByOther,
                     Node(State(openAction: "edit", locked: true, have: 1, head: 2), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.Outdated, Node(State(have: 1, head: 2), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.OpenedAdd, Node(State(openAction: "add", have: null, head: 1), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.OpenedDelete, Node(State(openAction: "move/delete"), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.NotSynced, Node(State(have: null, head: 1), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.OpenedByOther, Node(State(other: ["bob"]), "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.LocalOnly, Node(null, "/ws/a").Status);
        Assert.Equal(ExplorerFileStatus.Folder, FolderNode().Status);
        Assert.Equal(ExplorerFileStatus.None, Node(State(), "/ws/a").Status);
    }

    private static FileState State(
        int? have = 1, int? head = 1, string headAction = "add", string? openAction = null, int? openChange = null,
        bool unresolved = false, bool locked = false, IReadOnlyList<string>? other = null, string? localPath = "/ws/a.cpp") =>
        new("//d/a.cpp", "//c/a.cpp", localPath, have, head, headAction, "text", 1,
            openAction ?? (openChange is null ? null : "edit"), openChange, "text",
            unresolved, false, locked, other ?? [], null);

    private static ExplorerNodeViewModel Node(FileState? state, string? localPath) =>
        new(new DepotEntry(DepotEntryKind.File, "a.cpp", "//c/a.cpp", state) { DepotPath = state?.DepotPath }, localPath);

    private static ExplorerNodeViewModel FolderNode() =>
        new(new DepotEntry(DepotEntryKind.Folder, "Source", "//c/Source", null), "/ws/Source");
}
