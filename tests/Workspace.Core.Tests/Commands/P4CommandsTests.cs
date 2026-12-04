using Workspace.Core.Backend;
using Workspace.Core.Commands;

namespace Workspace.Core.Tests.Commands;

public sealed class P4CommandsTests
{
    [Fact]
    public void FileLog_PagesWithRevisionRange()
    {
        Assert.Equal(["-l", "-t", "-m", "50", "//a/b.cpp"], P4Commands.FileLog("//a/b.cpp", null, 50).Args);
        Assert.Equal(["-l", "-t", "-m", "50", "//a/b.cpp#1,#9"], P4Commands.FileLog("//a/b.cpp", 10, 50).Args);
        Assert.Throws<ArgumentOutOfRangeException>(() => P4Commands.FileLog("//a/b.cpp", 1, 50));
    }

    [Fact]
    public void FolderHistory_PagesWithAtLessOrEqual()
    {
        Assert.Equal("//c/Source/...@<=99", P4Commands.FolderHistory("//c/Source/", 100, 20).Args[^1]);
        Assert.Equal("//c/Source/...", P4Commands.FolderHistory("//c/Source", null, 20).Args[^1]);
    }

    [Fact]
    public void FstatDir_NoFieldFilter()
    {
        var command = P4Commands.FstatDir("//c/Docs");

        Assert.Equal(["//c/Docs/*"], command.Args);
        Assert.True(command.Tagged);
    }

    [Fact]
    public void DefaultChange_IsNamedDefault()
    {
        Assert.Equal(["-c", "default"], P4Commands.Reopen(0, ["//c/a"]).Args);
        Assert.Equal(["-c", "12"], P4Commands.Edit(12, ["//c/a"]).Args);
    }

    [Fact]
    public void FileLists_GoThroughStdin()
    {
        var command = P4Commands.Revert(5, ["//c/a", "//c/b"], unchangedOnly: true);

        Assert.Equal(["-a", "-c", "5"], command.Args);
        Assert.Equal(["//c/a", "//c/b"], command.FileArgsViaStdin);
    }

    [Fact]
    public void EmptyRequiredFileList_Throws()
    {
        Assert.Throws<ArgumentException>(() => P4Commands.SyncPaths([]));
        Assert.Throws<ArgumentException>(() => P4Commands.Revert(5, [], unchangedOnly: false));
    }

    [Fact]
    public void SyncPaths_ForceAddsTheFlag()
    {
        var normal = P4Commands.SyncPaths(["//c/a"]);
        var forced = P4Commands.SyncPaths(["D:/ws/a.uasset"], force: true);

        Assert.Empty(normal.Args);
        Assert.Equal(["-f"], forced.Args);
        Assert.Equal(["D:/ws/a.uasset"], forced.FileArgsViaStdin);
    }

    [Fact]
    public void OptionalFileList_EmptyMeansAll()
    {
        Assert.Null(P4Commands.DeleteShelf(5, []).FileArgsViaStdin);
        Assert.Null(P4Commands.ResolveAuto(null, null).FileArgsViaStdin);
    }

    [Fact]
    public void ChangeSpecCommands_Untagged()
    {
        Assert.False(P4Commands.ChangeSpecOut(9).Tagged);
        var input = P4Commands.ChangeSpecIn("spec");
        Assert.False(input.Tagged);
        Assert.Equal("spec", input.StdinText);
    }

    [Fact]
    public void Login_UntaggedWithoutClient()
    {
        var command = P4Commands.Login("pw");

        Assert.False(command.Tagged);
        Assert.False(command.UseClient);
        Assert.Equal("pw\n", command.StdinText);
    }

    [Fact]
    public void LoginSso_UntaggedWithoutClientAndNoStdin()
    {
        var command = P4Commands.LoginSso();

        Assert.False(command.Tagged);
        Assert.False(command.UseClient);
        Assert.Null(command.StdinText);
    }

    [Fact]
    public void SyncWorkspace_BackgroundWithOptionalParallel()
    {
        var single = P4Commands.SyncWorkspace("c", 42, 1);
        var parallel = P4Commands.SyncWorkspace("c", 42, 4);

        Assert.Equal(P4Priority.Background, single.Priority);
        Assert.Equal(["//c/...@42"], single.Args);
        Assert.Equal(["--parallel=threads=4", "//c/...@42"], parallel.Args);
    }

    [Fact]
    public void Tickets_Untagged() => Assert.False(P4Commands.Tickets().Tagged);
}
