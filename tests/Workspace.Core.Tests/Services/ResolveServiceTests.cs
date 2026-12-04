using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class ResolveServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "resolve-" + Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AutoResolve_SeedConflict_StaysUnresolvedThenAcceptTheirsResolvesIt()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var service = CreateService(server);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);

        var remaining = await service.AutoResolveAsync(ctx, change: null, [seed.UnresolvedFile], Ct);
        Assert.Contains(seed.UnresolvedFile, remaining);

        await service.AcceptTheirsAsync(ctx, [seed.UnresolvedFile], Ct);

        remaining = await service.AutoResolveAsync(ctx, change: null, [seed.UnresolvedFile], Ct);
        Assert.Empty(remaining);
    }

    [IntegrationFact]
    public async Task AutoResolve_NonOverlappingChanges_MergesBothSides()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var depotPath = seed.DevStream + "/Docs/merge.txt";
        var localPath = seed.DevLocalPath(depotPath);
        var otherPath = Path.Combine(seed.OtherClientRoot, "Docs", "merge.txt");

        // The seed leaves an unresolved file in the default changelist; this test submits a different one.
        await server.RunP4Async(["revert", seed.UnresolvedFile], ct: Ct);

        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "a\nb\nc\n", Ct);
        await server.RunP4Async(["add", localPath], ct: Ct);
        await server.RunP4Async(["submit", "-d", "Add merge file"], ct: Ct);
        await server.RunP4Async(["sync", "-q"], ct: Ct);

        // The tester edits the first line at revision 1.
        await server.RunP4Async(["edit", depotPath], ct: Ct);
        await File.WriteAllTextAsync(localPath, "A\nb\nc\n", Ct);

        // The other user edits the last line and submits revision 2.
        Directory.CreateDirectory(Path.GetDirectoryName(otherPath)!);
        await server.RunP4Async(["sync", "-q", depotPath], user: seed.OtherUser, client: seed.OtherClient, ct: Ct);
        await server.RunP4Async(["edit", depotPath], user: seed.OtherUser, client: seed.OtherClient, ct: Ct);
        await File.WriteAllTextAsync(otherPath, "a\nb\nC\n", Ct);
        await server.RunP4Async(["submit", "-d", "Other edits merge file"], user: seed.OtherUser, client: seed.OtherClient, ct: Ct);

        // Syncing the opened file schedules a resolve between the working file and revision 2.
        await server.RunP4Async(["sync", "-q", depotPath], ct: Ct);

        var service = CreateService(server);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);
        var remaining = await service.AutoResolveAsync(ctx, change: null, [depotPath], Ct);

        Assert.Empty(remaining);
        var merged = await File.ReadAllTextAsync(localPath, Ct);
        Assert.Equal("A\nb\nC\n", merged);
    }

    [IntegrationFact]
    public async Task GetMergeInputs_ContentResolve_ReturnsBaseTheirsAndYours()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var service = CreateService(server);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);

        var inputs = await service.GetMergeInputsAsync(ctx, seed.UnresolvedFile, Ct);

        Assert.Equal(seed.UnresolvedFile, inputs.DepotPath);
        Assert.Equal(seed.DevLocalPath(seed.UnresolvedFile), inputs.LocalPath);
        Assert.NotEmpty(inputs.Base);
        Assert.NotEmpty(inputs.Theirs);
        Assert.NotEmpty(inputs.Yours);
        Assert.StartsWith(seed.UnresolvedFile, inputs.TheirsSpec, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ResolveService CreateService(P4TestServer server)
    {
        var paths = AppPaths.Create(_root);
        Directory.CreateDirectory(paths.TempDirectory);
        var runner = new P4Runner(
            new TestOptionsMonitor<P4Options>(new P4Options
            {
                P4Path = server.P4Path,
                Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase),
            }),
            new RecordingCommandLog(), TimeProvider.System, NullLogger<P4Runner>.Instance);
        var content = new ContentService(runner, paths);
        return new ResolveService(runner, content, new ChangeNotifier(NullLogger<ChangeNotifier>.Instance), paths);
    }
}
