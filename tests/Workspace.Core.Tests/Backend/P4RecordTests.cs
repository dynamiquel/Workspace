using Workspace.Core.Backend;

namespace Workspace.Core.Tests.Backend;

public sealed class P4RecordTests
{
    [Fact]
    public void GetIndexed_Describe_ReturnsEveryFileInOrder()
    {
        var describe = Assert.Single(Fixtures.Records("describe_submitted"));

        var files = describe.GetIndexed("depotFile");

        Assert.Equal(9, files.Count);
        Assert.Equal("//demo/Dev/Bin/data.bin", files[0]["depotFile"]);
        Assert.Equal("add", files[0]["action"]);
        Assert.Equal("//demo/Dev/Source/Sub/C.cs", files[8]["depotFile"]);
        Assert.Equal("4", describe.Get("change"));
    }

    [Fact]
    public void GetIndexed_Filelog_ReturnsRevisionsNewestFirst()
    {
        var filelog = Assert.Single(Fixtures.Records("filelog_s"));

        var revisions = filelog.GetIndexed("rev");

        Assert.Equal(["3", "2", "1"], revisions.Select(r => r["rev"]));
        Assert.Equal("A.cpp revision 3", revisions[0]["desc"]);
        Assert.True(revisions[0].ContainsKey("digest"));
    }

    [Fact]
    public void GetIndexed_IgnoresCommaKeysAndOtherFields()
    {
        var record = new P4Record(new Dictionary<string, string>
        {
            ["depotFile"] = "//demo/Dev/a.cpp",
            ["rev0"] = "2",
            ["change0"] = "20",
            ["how0,0"] = "copy from",
            ["file0,0"] = "//demo/Main/a.cpp",
            ["rev1"] = "1",
            ["change1"] = "10",
        });

        var revisions = record.GetIndexed("rev");

        Assert.Equal(2, revisions.Count);
        Assert.Equal(new Dictionary<string, string> { ["rev"] = "2", ["change"] = "20" }, revisions[0]);
    }

    [Fact]
    public void GetIndexed_StopsAtFirstGap()
    {
        var record = new P4Record(new Dictionary<string, string> { ["depotFile0"] = "a", ["depotFile2"] = "c" });

        Assert.Single(record.GetIndexed("depotFile"));
    }

    [Fact]
    public void GetIndexed_DoubleDigitIndexes()
    {
        var fields = Enumerable.Range(0, 12).ToDictionary(i => $"depotFile{i}", i => $"f{i}");

        var files = new P4Record(fields).GetIndexed("depotFile");

        Assert.Equal(12, files.Count);
        Assert.Equal("f11", files[11]["depotFile"]);
    }

    [Fact]
    public void GetTime_EpochSeconds_ReturnsUtc()
    {
        var record = new P4Record(new Dictionary<string, string> { ["time"] = "1796219450" });

        Assert.Equal(new DateTimeOffset(2026, 12, 2, 13, 50, 50, TimeSpan.Zero), record.GetTime("time"));
        Assert.Null(record.GetTime("missing"));
    }

    [Fact]
    public void GetInt_ParsesStringsAndRejectsOthers()
    {
        var record = Assert.Single(Fixtures.Records("changes_pending_client"));

        Assert.Equal(9, record.GetInt("change"));
        Assert.Null(record.GetInt("client"));
        Assert.NotNull(record.GetLong("time"));
    }

    [Fact]
    public void Has_EmptyValuedFlag_IsTrue()
    {
        var record = Assert.Single(Fixtures.Records("changes_pending_client"));

        Assert.True(record.Has("shelved"));
        Assert.Equal("", record.Get("shelved"));
    }

    [Fact]
    public void Require_Missing_ThrowsParseError()
    {
        var record = new P4Record(new Dictionary<string, string> { ["change"] = "1" });

        var error = Assert.Throws<P4Exception>(() => record.Require("depotFile"));

        Assert.Equal(P4ErrorKind.ParseError, error.Kind);
    }
}
