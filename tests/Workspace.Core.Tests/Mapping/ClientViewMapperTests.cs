using Workspace.Core.Backend;
using Workspace.Core.Mapping;

namespace Workspace.Core.Tests.Mapping;

public sealed class ClientViewMapperTests
{
    private static readonly string[] StreamView =
    [
        "//demo/Dev/... //c/...",
        "-//demo/Dev/Intermediate/... //c/Intermediate/...",
        "-//demo/Dev/....tmp //c/....tmp",
        "//demo/Main/Shared/... //c/Shared/...",
        "-//demo/Dev/Source/Sub/... //c/Source/Sub/...",
        "//demo/Dev/Source/Sub/Keep/... //c/Source/Sub/Keep/...",
    ];

    private readonly ClientViewMapper _mapper = new("c", StreamView, caseSensitive: true);

    [Fact]
    public void Parse_ModifiersAndQuotes()
    {
        var mapper = new ClientViewMapper("c",
        [
            "//d/a/... //c/a/...",
            "-//d/b/... //c/b/...",
            "+//d/o/... //c/o/...",
            "&//d/r/... //c/r/...",
            "\"//d/x y/...\" \"//c/x y/...\"",
            "\"-//d/x y/tmp/...\" \"//c/x y/tmp/...\"",
            "-\"//d/p q/...\" \"//c/p q/...\"",
            "  ",
        ], caseSensitive: true);

        Assert.Equal(
        [
            new ViewLine(MappingType.Include, "//d/a/...", "//c/a/..."),
            new ViewLine(MappingType.Exclude, "//d/b/...", "//c/b/..."),
            new ViewLine(MappingType.Overlay, "//d/o/...", "//c/o/..."),
            new ViewLine(MappingType.Overlay, "//d/r/...", "//c/r/..."),
            new ViewLine(MappingType.Include, "//d/x y/...", "//c/x y/..."),
            new ViewLine(MappingType.Exclude, "//d/x y/tmp/...", "//c/x y/tmp/..."),
            new ViewLine(MappingType.Exclude, "//d/p q/...", "//c/p q/..."),
        ], mapper.Lines);
    }

    [Fact]
    public void Parse_SingleToken_Throws()
    {
        Assert.Equal(P4ErrorKind.ParseError, Assert.Throws<P4Exception>(() => new ClientViewMapper("c", ["//d/..."], true)).Kind);
    }

    [Theory]
    [InlineData("//c/Source/A.cpp", true)]
    [InlineData("//c/Deep/er/still/file.txt", true)]
    [InlineData("//c/Intermediate/x.obj", false)]
    [InlineData("//c/Intermediate/Obj/x.obj", false)]
    [InlineData("//c/Source/notes.tmp", false)]
    [InlineData("//c/Source/notes.tmp.bak", true)]
    [InlineData("//c/Shared/lib.txt", true)]
    [InlineData("//c/Source/Sub/C.cs", false)]
    [InlineData("//c/Source/Sub/Keep/K.cs", true)]
    [InlineData("//c/Source/Sub/Keep/K.tmp", true)]
    [InlineData("//other/Source/A.cpp", false)]
    public void IsClientFileMapped_LastMatchingLineDecides(string path, bool expected) =>
        Assert.Equal(expected, _mapper.IsClientFileMapped(path));

    [Fact]
    public void IsClientFileMapped_NoMatchingLine_False()
    {
        var mapper = new ClientViewMapper("c", ["//d/Only/... //c/Only/..."], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/Only/a.txt"));
        Assert.False(mapper.IsClientFileMapped("//c/Else/a.txt"));
    }

    [Fact]
    public void IsClientFileMapped_StarStaysInFolder()
    {
        var mapper = new ClientViewMapper("c", ["//d/src/*.cpp //c/cpp/*.cpp"], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/cpp/a.cpp"));
        Assert.False(mapper.IsClientFileMapped("//c/cpp/sub/a.cpp"));
        Assert.False(mapper.IsClientFileMapped("//c/cpp/a.h"));
    }

    [Fact]
    public void IsClientFileMapped_LaterLineRemapsDepotFile()
    {
        var mapper = new ClientViewMapper("c", ["//d/... //c/...", "//d/src/*.cpp //c/cpp/*.cpp"], caseSensitive: true);

        Assert.False(mapper.IsClientFileMapped("//c/src/a.cpp"));
        Assert.True(mapper.IsClientFileMapped("//c/cpp/a.cpp"));
        Assert.True(mapper.IsClientFileMapped("//c/src/a.h"));
    }

    [Fact]
    public void IsClientFileMapped_OverlayKeepsEarlierLine()
    {
        var mapper = new ClientViewMapper("c", ["//d/... //c/...", "+//e/docs/... //c/docs/..."], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/docs/a.txt"));
        Assert.Equal(MappingType.Overlay, mapper.Lines[1].Type);
    }

    [Fact]
    public void IsClientFileMapped_DittoMapsBothPlaces()
    {
        var mapper = new ClientViewMapper("c", ["//d/... //c/...", "&//d/shared/... //c/copy/..."], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/shared/a.txt"));
        Assert.True(mapper.IsClientFileMapped("//c/copy/a.txt"));
    }

    [Fact]
    public void IsClientFileMapped_PositionalWildcards()
    {
        var mapper = new ClientViewMapper("c", ["//d/%%1/%%2.txt //c/%%2/%%1.md"], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/b/a.md"));
        Assert.False(mapper.IsClientFileMapped("//c/b/x/a.md"));
    }

    [Fact]
    public void IsClientFileMapped_RegexCharactersAreLiteral()
    {
        var mapper = new ClientViewMapper("c", ["//d/a(1)+[x].y/... //c/a(1)+[x].y/..."], caseSensitive: true);

        Assert.True(mapper.IsClientFileMapped("//c/a(1)+[x].y/f"));
        Assert.False(mapper.IsClientFileMapped("//c/a1+x.y/f"));
        Assert.False(mapper.IsClientFileMapped("//c/a(1)+[x]zy/f"));
    }

    [Fact]
    public void IsClientFileMapped_CaseInsensitive()
    {
        var insensitive = new ClientViewMapper("c", StreamView, caseSensitive: false);

        Assert.False(insensitive.IsClientFileMapped("//c/INTERMEDIATE/x.obj"));
        Assert.True(insensitive.IsClientFileMapped("//C/source/a.cpp"));
        Assert.True(_mapper.IsClientFileMapped("//c/INTERMEDIATE/x.obj"));
    }

    [Theory]
    [InlineData("//c", true)]
    [InlineData("//c/", true)]
    [InlineData("//c/Source", true)]
    [InlineData("//c/Intermediate", false)]
    [InlineData("//c/Intermediate/Obj", false)]
    [InlineData("//c/Source/Sub", true)]
    [InlineData("//c/Source/Sub/Keep", true)]
    [InlineData("//c/Source/Sub/Other", false)]
    [InlineData("//c/IntermediateX", true)]
    public void IsClientDirRelevant_StreamView(string dir, bool expected) =>
        Assert.Equal(expected, _mapper.IsClientDirRelevant(dir));

    [Fact]
    public void IsClientDirRelevant_NarrowView()
    {
        var mapper = new ClientViewMapper("c", ["//d/Game/Shared/... //c/Game/Shared/..."], caseSensitive: true);

        Assert.True(mapper.IsClientDirRelevant("//c"));
        Assert.True(mapper.IsClientDirRelevant("//c/Game"));
        Assert.True(mapper.IsClientDirRelevant("//c/Game/Shared/Deep"));
        Assert.False(mapper.IsClientDirRelevant("//c/Game/Other"));
        Assert.False(mapper.IsClientDirRelevant("//c/Tools"));
    }

    [Fact]
    public void IsClientDirRelevant_PatternExcludeDoesNotHideFolder()
    {
        Assert.True(_mapper.IsClientDirRelevant("//c/Docs"));
    }

    [Fact]
    public void ClientToLocal_UnescapesUnderRoot()
    {
        var sep = Path.DirectorySeparatorChar;
        var root = sep + "ws" + sep + "dev" + sep;

        Assert.Equal($"{sep}ws{sep}dev{sep}Docs{sep}odd@name#1.txt", _mapper.ClientToLocal("//c/Docs/odd%40name%231.txt", root));
        Assert.Equal(root, _mapper.ClientToLocal("//c", root));
        Assert.Null(_mapper.ClientToLocal("//cx/Docs/a.txt", root));
        Assert.Null(_mapper.ClientToLocal("//other/Docs/a.txt", root));
    }

    [Fact]
    public void LocalToClient_EscapesAndAcceptsBothSeparators()
    {
        Assert.Equal("//c/Docs/odd%40name%231.txt", _mapper.LocalToClient("/ws/dev/Docs/odd@name#1.txt", "/ws/dev/"));
        Assert.Equal(OperatingSystem.IsWindows() ? "//c/a/b.txt" : "//c/a\\b.txt", _mapper.LocalToClient("/ws/dev/a\\b.txt", "/ws/dev"));
        Assert.Equal("//c", _mapper.LocalToClient("/ws/dev", "/ws/dev"));
        Assert.Null(_mapper.LocalToClient("/ws/devx/a.txt", "/ws/dev"));
        Assert.Null(_mapper.LocalToClient("/elsewhere/a.txt", "/ws/dev"));
    }

    [Theory]
    [InlineData("//c/../outside.txt")]
    [InlineData("//c/Docs/../../outside.txt")]
    [InlineData("//c/./a.txt")]
    public void ClientToLocal_RejectsDotSegments(string clientPath)
    {
        Assert.Null(_mapper.ClientToLocal(clientPath, "/ws/dev"));
    }

    [Theory]
    [InlineData("/ws/dev/../outside.txt")]
    [InlineData("/ws/dev/Docs/../../outside.txt")]
    [InlineData("/ws/dev/./a.txt")]
    public void LocalToClient_RejectsDotSegments(string localPath)
    {
        Assert.Null(_mapper.LocalToClient(localPath, "/ws/dev"));
    }

    [Fact]
    public void LocalToClient_RootCaseFollowsPlatform()
    {
        var result = _mapper.LocalToClient("/WS/Dev/a.txt", "/ws/dev");

        Assert.Equal(OperatingSystem.IsWindows() ? "//c/a.txt" : null, result);
    }

    [Fact]
    public void ClientToLocal_LocalToClient_RoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "ws");
        const string clientPath = "//c/a b/c%2Ad/e%25f.txt";

        Assert.Equal(clientPath, _mapper.LocalToClient(_mapper.ClientToLocal(clientPath, root)!, root));
    }

    [Theory]
    [InlineData("//demo/Dev/Source", "//c/Source")]
    [InlineData("//demo/Dev/Source/Sub", null)]
    [InlineData("//demo/Main/Shared", "//c/Shared")]
    [InlineData("//demo/Dev/Intermediate", null)]
    [InlineData("//demo/Other", null)]
    public void DepotToClientDir_MapsFoldersThroughTheView(string depotPath, string? expected) =>
        Assert.Equal(expected, _mapper.DepotToClientDir(depotPath));

    [Theory]
    [InlineData("//demo/Dev/Source/A.cpp", "//c/Source/A.cpp")]
    [InlineData("//demo/Main/Shared/lib.txt", "//c/Shared/lib.txt")]
    [InlineData("//demo/Dev/Intermediate/x.obj", null)]
    public void DepotToClient_MapsFilesThroughTheView(string depotPath, string? expected) =>
        Assert.Equal(expected, _mapper.DepotToClient(depotPath));

    [Theory]
    [InlineData("//c/Source", "//demo/Dev/Source")]
    [InlineData("//c/Shared", "//demo/Main/Shared")]
    [InlineData("//c/Source/Sub", null)]
    public void ClientToDepotDir_MapsFoldersBackToTheDepot(string clientPath, string? expected) =>
        Assert.Equal(expected, _mapper.ClientToDepotDir(clientPath));

    [Theory]
    [InlineData("//c/Source/A.cpp", "//demo/Dev/Source/A.cpp")]
    [InlineData("//c/Shared/lib.txt", "//demo/Main/Shared/lib.txt")]
    [InlineData("//other/A.cpp", null)]
    public void ClientToDepot_MapsFilesBackToTheDepot(string clientPath, string? expected) =>
        Assert.Equal(expected, _mapper.ClientToDepot(clientPath));
}
