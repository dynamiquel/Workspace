using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Tests.Commands;

public sealed class RecordMappersTests
{
    private const string Client = "tester-dev";

    // Each capture run uses a fresh temp root; info.jsonl comes from the same run.
    private static readonly string Root = Fixtures.Records("info")[0].Require("clientRoot");

    [Fact]
    public void ToFileState_OpenedByUsAndOther()
    {
        var states = FileStates("fstat_dir_source_full");

        var header = Assert.Single(states, s => s.DepotPath == "//demo/Dev/Source/B.h");
        Assert.Equal("//tester-dev/Source/B.h", header.ClientPath);
        Assert.Equal(Path.Combine(Root, "Source", "B.h"), header.LocalPath);
        Assert.Equal("edit", header.OpenAction);
        Assert.Equal(9, header.OpenChange);
        Assert.Equal("text", header.OpenType);
        Assert.Equal(["other@other-dev"], header.OtherOpenedBy);
        Assert.False(header.LockedByOther);
        Assert.True(header.IsOpened);
        Assert.False(header.IsOutdated);
    }

    [Fact]
    public void ToFileState_Outdated()
    {
        var state = Assert.Single(FileStates("fstat_dir_sub_full"));

        Assert.Equal(1, state.HaveRev);
        Assert.Equal(2, state.HeadRev);
        Assert.Equal(7, state.HeadChange);
        Assert.True(state.IsOutdated);
        Assert.True(state.IsSynced);
        Assert.False(state.IsOpened);
        Assert.Null(state.OpenChange);
        Assert.Null(state.OpenType);
    }

    [Fact]
    public void ToFileState_DefaultChangeAndUnresolved()
    {
        var readme = Assert.Single(FileStates("fstat_opened_full"), s => s.DepotPath == "//demo/Dev/Docs/readme.txt");

        Assert.Equal(0, readme.OpenChange);
        Assert.True(readme.NeedsResolve);
    }

    [Fact]
    public void ToFileState_LockedByOther()
    {
        var bin = Assert.Single(FileStates("fstat_otheropen_all_fields"), s => s.DepotPath == "//demo/Dev/Bin/data.bin");

        Assert.True(bin.LockedByOther);
        Assert.False(bin.OurLock);
        Assert.Equal(["other@other-dev"], bin.OtherOpenedBy);
        Assert.False(bin.IsOpened);
    }

    [Fact]
    public void ToFileState_OddName_ClientPathEscaped()
    {
        var state = Assert.Single(FileStates("fstat_odd_name"));

        Assert.Equal("//tester-dev/Docs/odd%40name%231.txt", state.ClientPath);
        Assert.EndsWith("odd@name#1.txt", state.LocalPath);
    }

    [Fact]
    public void ToFileState_ClientSyntaxClientFile_KeptAndMoveSource()
    {
        var states = FileStates("opened_change");

        var moved = Assert.Single(states, s => s.OpenAction == "move/add");
        Assert.Equal("//tester-dev/Docs/utf16-moved.txt", moved.ClientPath);
        Assert.Null(moved.LocalPath);
        Assert.Equal("//demo/Dev/Docs/utf16.txt", moved.MovedFrom);
        Assert.Null(Assert.Single(states, s => s.OpenAction == "move/delete").MovedFrom);
    }

    [Fact]
    public void ToFileState_OutsideRoot_NoClientPath()
    {
        var record = new P4Record(new Dictionary<string, string> { ["depotFile"] = "//demo/Dev/a.txt", ["clientFile"] = "/elsewhere/a.txt" });

        var state = RecordMappers.ToFileState(record, Client, Root);

        Assert.Null(state.ClientPath);
        Assert.Equal("/elsewhere/a.txt", state.LocalPath);
    }

    [Fact]
    public void ToChangelistSummary_Pending()
    {
        var summary = RecordMappers.ToChangelistSummary(Assert.Single(Fixtures.Records("changes_pending_client")));

        Assert.Equal(9, summary.Number);
        Assert.Equal("tester", summary.User);
        Assert.Equal(Client, summary.Client);
        Assert.Equal(ChangelistStatus.Pending, summary.Status);
        Assert.True(summary.HasShelvedFiles);
        Assert.Equal("Pending work\n\nSecond line of the description", summary.Description);
        Assert.True(summary.Time > DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public void ToChangelistSummary_Submitted()
    {
        var summaries = Fixtures.Records("changes_folder").Select(RecordMappers.ToChangelistSummary).ToList();

        Assert.Equal([7, 6], summaries.Select(s => s.Number));
        Assert.All(summaries, s => Assert.Equal(ChangelistStatus.Submitted, s.Status));
        Assert.All(summaries, s => Assert.False(s.HasShelvedFiles));
        Assert.Equal("A.cpp revision 3", summaries[1].Description);
    }

    [Fact]
    public void ToFileRevisions_NewestFirst()
    {
        var revisions = RecordMappers.ToFileRevisions(Assert.Single(Fixtures.Records("filelog")));

        Assert.Equal([3, 2], revisions.Select(r => r.Rev));
        Assert.Equal([6, 5], revisions.Select(r => r.Change));
        Assert.All(revisions, r => Assert.Equal("//demo/Dev/Source/A.cpp", r.DepotPath));
        Assert.Equal("A.cpp revision 3", revisions[0].Description);
        Assert.Equal("edit", revisions[0].Action);
        Assert.Equal("tester", revisions[0].User);
        Assert.Equal(Client, revisions[0].Client);
        Assert.NotNull(revisions[0].Digest);
        Assert.Equal(11, revisions[0].FileSize);
    }

    [Fact]
    public void ToSubmittedChangelist_AllFiles()
    {
        var change = RecordMappers.ToSubmittedChangelist(Assert.Single(Fixtures.Records("describe_submitted")));

        Assert.Equal(4, change.Summary.Number);
        Assert.Equal("Initial Dev content", change.Summary.Description);
        Assert.Equal(9, change.Files.Count);
        var binary = change.Files[0];
        Assert.Equal(new SubmittedFile("//demo/Dev/Bin/data.bin", 1, "add", "binary", binary.Digest, 10), binary);
        Assert.Contains(change.Files, f => f.DepotPath == "//demo/Dev/Docs/odd%40name%231.txt");
    }

    [Fact]
    public void ToShelvedFiles_WithDigests()
    {
        var files = RecordMappers.ToShelvedFiles(Assert.Single(Fixtures.Records("describe_shelved")));

        Assert.Equal(["//demo/Dev/Source/A.cpp", "//demo/Dev/Source/B.h"], files.Select(f => f.DepotPath));
        Assert.All(files, f => Assert.NotNull(f.Digest));
        Assert.Equal("edit", files[0].Action);
        Assert.Equal("text", files[0].Type);
    }

    [Fact]
    public void ToClientInfo_Spec_ViewInOrder()
    {
        var client = RecordMappers.ToClientInfo(Assert.Single(Fixtures.Records("client_o")));

        Assert.Equal(Client, client.Name);
        Assert.Equal(Root, client.Root);
        Assert.Equal("//demo/Dev", client.Stream);
        Assert.Equal("tester", client.Owner);
        Assert.Equal("local", client.LineEnd);
        Assert.Equal("Created by tester.", client.Description);
        Assert.Equal(
            ["//demo/Dev/... //tester-dev/...", "-//demo/Dev/Intermediate/... //tester-dev/Intermediate/...", "//demo/Main/Shared/... //tester-dev/Shared/..."],
            client.ViewLines);
    }

    [Fact]
    public void ToClientInfo_ListRecord()
    {
        var clients = Fixtures.Records("clients_user").Select(RecordMappers.ToClientInfo).ToList();

        Assert.Equal([Client, "tester-main"], clients.Select(c => c.Name));
        Assert.All(clients, c => Assert.Empty(c.ViewLines));
        Assert.Equal("//demo/Main", clients[1].Stream);
    }

    [Fact]
    public void ToServerInfo_KnownClient()
    {
        var info = RecordMappers.ToServerInfo(Assert.Single(Fixtures.Records("info")));

        Assert.Equal("tester", info.UserName);
        Assert.Equal(Client, info.ClientName);
        Assert.Equal(Root, info.ClientRoot);
        Assert.Equal("//demo/Dev", info.ClientStream);
        Assert.False(string.IsNullOrEmpty(info.ClientHost));
        Assert.True(info.CaseSensitive);
        Assert.False(info.Unicode);
        Assert.StartsWith("P4D/", info.ServerVersion);
    }

    [Fact]
    public void ToServerInfo_UnknownClient()
    {
        var record = new P4Record(new Dictionary<string, string>
        {
            ["serverAddress"] = "host:1666",
            ["serverVersion"] = "P4D/NTX64/2026.1",
            ["userName"] = "me",
            ["clientName"] = "*unknown*",
            ["clientRoot"] = "C:\\",
            ["caseHandling"] = "insensitive",
            ["unicode"] = "enabled",
        });

        var info = RecordMappers.ToServerInfo(record);

        Assert.Null(info.ClientName);
        Assert.Null(info.ClientRoot);
        Assert.False(info.CaseSensitive);
        Assert.True(info.Unicode);
    }

    [Fact]
    public void ToServerInfo_MissingServerAddress_UsesTheConfiguredPort()
    {
        // Some proxy/replica setups return no serverAddress at all.
        var record = new P4Record(new Dictionary<string, string>
        {
            ["serverVersion"] = "P4D/LINUX26X86_64/2025.2/1234567",
            ["userName"] = "me",
            ["clientName"] = "test-client",
            ["caseHandling"] = "sensitive",
            ["peerAddress"] = "10.0.0.5:1666",
        });

        var info = RecordMappers.ToServerInfo(record, "ssl:perforce.example:1666");

        Assert.Equal("ssl:perforce.example:1666", info.ServerAddress);
    }

    [Theory]
    [InlineData("ssoAuth", "required")]
    [InlineData("ssoAuth", "optional")]
    [InlineData("externalAuth", "enabled")]
    public void ToServerInfo_SsoFields_FlagTheLoginFlow(string field, string value)
    {
        var record = new P4Record(new Dictionary<string, string>
        {
            ["serverVersion"] = "P4D/LINUX26X86_64/2025.2/1234567",
            ["userName"] = "me",
            ["clientName"] = "test-client",
            ["caseHandling"] = "sensitive",
            [field] = value,
        });

        var info = RecordMappers.ToServerInfo(record);

        Assert.True(info.UsesSso);
    }

    [Fact]
    public void ToStreamInfo_Parents()
    {
        var streams = Fixtures.Records("streams").Select(RecordMappers.ToStreamInfo).ToList();

        Assert.Equal(new StreamInfo("//demo/Dev", "Dev", "development", "//demo/Main"), streams[0]);
        Assert.Equal(new StreamInfo("//demo/Main", "Main", "mainline", null), streams[1]);
    }

    [Fact]
    public void ToFolderEntry_DepotSyntaxDirs_UnderClientPath()
    {
        var entries = Fixtures.Records("dirs_client_root").Select(r => RecordMappers.ToFolderEntry(r, "//tester-dev")).ToList();

        Assert.Equal(["Bin", "Docs", "Source", "Shared"], entries.Select(e => e.Name));
        Assert.Equal("//tester-dev/Shared", entries[3].ClientPath);
        Assert.All(entries, e => Assert.Equal(DepotEntryKind.Folder, e.Kind));
    }

    [Fact]
    public void ToFileEntry_UnescapedName()
    {
        var state = Assert.Single(FileStates("fstat_odd_name"));

        var entry = RecordMappers.ToFileEntry(state, "//tester-dev/Docs");

        Assert.Equal("odd@name#1.txt", entry.Name);
        Assert.Equal("//tester-dev/Docs/odd%40name%231.txt", entry.ClientPath);
        Assert.Same(state, entry.State);
    }

    [Fact]
    public void ToCreatedChange_ParsesNumber()
    {
        Assert.Equal(11, RecordMappers.ToCreatedChange(Fixtures.Text("change_i_untagged")));
        Assert.Equal(P4ErrorKind.ParseError, Assert.Throws<P4Exception>(() => RecordMappers.ToCreatedChange("nope")).Kind);
    }

    [Theory]
    [InlineData("default", 0)]
    [InlineData("42", 42)]
    public void ParseChange_DefaultIsZero(string text, int expected) => Assert.Equal(expected, RecordMappers.ParseChange(text));

    private static List<FileState> FileStates(string fixture) =>
        [.. Fixtures.Records(fixture).Select(r => RecordMappers.ToFileState(r, Client, Root))];
}
