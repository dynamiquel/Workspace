using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Mapping;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Mapping;

[Trait("Category", "Integration")]
public sealed class ClientViewMapperIntegrationTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private const string Client = "mapper-test";

    private static readonly string[] View =
    [
        "//demo/Dev/... //mapper-test/...",
        "-//demo/Dev/Intermediate/... //mapper-test/Intermediate/...",
        "-//demo/Dev/....tmp //mapper-test/....tmp",
        "//demo/Main/Shared/... //mapper-test/Shared/...",
        "+//demo/Main/Docs/... //mapper-test/Docs/...",
        "\"//demo/Dev/x y/...\" \"//mapper-test/a b/...\"",
        "//demo/Dev/Source/*.cpp //mapper-test/Cpp/*.cpp",
        "-//demo/Dev/Source/Sub/... //mapper-test/Source/Sub/...",
        "//demo/Dev/Source/Sub/Keep/... //mapper-test/Source/Sub/Keep/...",
        "//demo/Dev/Rename/%%1.txt //mapper-test/Renamed/%%1.md",
    ];

    private static readonly string[] Dirs =
    [
        "", "Source", "Source/Sub", "Source/Sub/Keep", "Source/Sub/Keep/Deep", "Intermediate", "Intermediate/Obj",
        "Shared", "Shared/Lib", "Docs", "Docs/Api", "a b", "a b/c d", "Cpp", "Cpp/Nested", "Renamed", "Other",
        "Other/Intermediate", "Rename", "Source/Intermediate",
    ];

    private static readonly string[] Names =
    [
        "f.cpp", "f.tmp", "g.h", "readme.txt", "x.tmp.bak", "note.md", "a b.txt", "UPPER.CPP", "data.bin", "odd%40at.txt",
    ];

    [IntegrationFact]
    public async Task IsClientFileMapped_MatchesP4Where()
    {
        var server = fixture.Server;
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(server.RootDirectory, "ws-mapper");
        var spec = $"Client:\t{Client}\nOwner:\t{server.User}\nRoot:\t{root}\nOptions:\tnoallwrite noclobber nocompress unlocked nomodtime normdir\n"
                   + "LineEnd:\tlocal\nView:\n" + string.Concat(View.Select(line => "\t" + line + "\n"));
        await server.RunP4Async(["client", "-i"], stdin: spec, client: Client, ct: ct);

        var clientSpec = new P4Record(Assert.Single((await server.RunP4Async(["-ztag", "-Mj", "client", "-o", Client], client: Client, ct: ct)).Records));
        var clientInfo = RecordMappers.ToClientInfo(clientSpec);
        var mapper = new ClientViewMapper(Client, clientInfo.ViewLines, caseSensitive: true);
        Assert.Equal(View.Length, mapper.Lines.Count);

        var paths = Dirs.SelectMany(dir => Names.Select(name => $"//{Client}/{(dir.Length == 0 ? "" : dir + "/")}{name}")).ToList();
        Assert.Equal(200, paths.Count);
        var where = await server.RunP4Async(["-ztag", "-Mj", "-x", "-", "where"], stdin: string.Join("\n", paths) + "\n", client: Client, ct: ct);

        // Unmapped paths come back as warnings, excluded ones as records with 'unmap'.
        var mappings = where.Records.Where(r => r.ContainsKey("clientFile") && !r.ContainsKey("unmap")).ToList();
        var mappedByP4 = mappings.Select(r => r["clientFile"]).ToHashSet(StringComparer.Ordinal);
        var mismatches = paths.Where(p => mapper.IsClientFileMapped(p) != mappedByP4.Contains(p))
            .Select(p => $"{p}: p4 {(mappedByP4.Contains(p) ? "mapped" : "unmapped")}")
            .ToList();
        Assert.Empty(mismatches);
        Assert.InRange(mappedByP4.Count, 50, 190);

        Assert.All(mappings, r => Assert.Equal(r["path"], mapper.ClientToLocal(r["clientFile"], clientInfo.Root)));
        Assert.All(mappings, r => Assert.Equal(r["clientFile"], mapper.LocalToClient(r["path"], clientInfo.Root)));
    }
}
