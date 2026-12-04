using Workspace.TestServer;

namespace Workspace.Core.Tests.TestServer;

[Trait("Category", "Integration")]
public sealed class P4TestServerTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private const string FileStateFields = "depotFile,headType,haveRev,headRev,action,change,unresolved,otherOpen,otherLock";

    [IntegrationFact]
    public async Task SeedData_CreatesExpectedState()
    {
        var ct = TestContext.Current.CancellationToken;
        var server = fixture.Server;
        var seed = fixture.Seed;

        var fstat = await server.RunP4Async(["-ztag", "-Mj", "fstat", "-T", FileStateFields, $"//{seed.DevClient}/..."], ct: ct);
        var files = fstat.Records.Where(r => r.ContainsKey("depotFile")).ToDictionary(r => r["depotFile"]);

        Assert.Contains(seed.SharedFile, files.Keys);
        Assert.Contains(seed.OddNameFile, files.Keys);
        Assert.Equal("binary", files[seed.BinaryFile]["headType"]);
        Assert.Equal("utf16", files[seed.Utf16File]["headType"]);
        Assert.Equal("utf8", files[seed.Utf8BomFile]["headType"]);

        Assert.Equal(("1", "2"), (files[seed.OutdatedFile]["haveRev"], files[seed.OutdatedFile]["headRev"]));
        Assert.True(files[seed.UnresolvedFile].ContainsKey("unresolved"));
        Assert.Equal("default", files[seed.UnresolvedFile]["change"]);
        Assert.True(files[seed.OtherOpenedFile].ContainsKey("otherOpen"));
        Assert.True(files[seed.LockedFile].ContainsKey("otherLock"));

        foreach (var pendingFile in seed.PendingFiles)
        {
            Assert.Equal("edit", files[pendingFile]["action"]);
            Assert.Equal(seed.PendingChange.ToString(), files[pendingFile]["change"]);
        }

        var shelf = Assert.Single((await server.RunP4Async(["-ztag", "-Mj", "describe", "-S", "-s", seed.PendingChange.ToString()], ct: ct)).Records);
        Assert.Equal(seed.PendingFiles.Order(), new[] { shelf["depotFile0"], shelf["depotFile1"] }.Order());

        var filelog = Assert.Single((await server.RunP4Async(["-ztag", "-Mj", "filelog", seed.HistoryFile], ct: ct)).Records);
        Assert.Equal(
            seed.HistoryChanges.Reverse().Select(c => c.ToString()),
            new[] { filelog["change0"], filelog["change1"], filelog["change2"] });

        var crlf = await File.ReadAllBytesAsync(seed.DevLocalPath(seed.CrlfFile), ct);
        Assert.Equal("line one\r\nline two\r\n"u8.ToArray(), crlf);
        Assert.True(File.Exists(seed.DevLocalPath(seed.OddNameFile)));
    }
}
