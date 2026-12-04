using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class FileActionsServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task EditAddDeleteMoveRevertAndSync_AllReachTheServerAndPublishScopes()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var notifier = new ChangeNotifier(NullLogger<ChangeNotifier>.Instance);
        var scopes = new List<ChangeScope>();
        notifier.Changed += (_, scope) => scopes.Add(scope);
        var actions = CreateService(server, notifier);
        var ctx = Context(server);

        // Sync a file that is behind head.
        await actions.SyncPathsAsync(ctx, [$"//{seed.DevClient}/Source/Sub/C.cs#head"], null, Ct);
        Assert.Contains(scopes, scope => scope is ChangeScope.Have);
        Assert.Equal(2, await HaveRevAsync(server, seed.OutdatedFile));

        // Edit, then move the opened file.
        await actions.EditAsync(ctx, 0, [seed.CrlfFile], Ct);
        Assert.Equal("edit", await ActionAsync(server, seed.CrlfFile));
        await actions.MoveAsync(ctx, 0, $"//{seed.DevClient}/Docs/crlf.txt", $"//{seed.DevClient}/Docs/crlf-moved.txt", Ct);
        Assert.Contains(scopes, scope => scope is ChangeScope.Files { DepotPaths.Count: 2 });

        // Add a local file.
        var added = Path.Combine(seed.DevClientRoot, "Docs", "added.txt");
        await File.WriteAllTextAsync(added, "added\n", Encoding.UTF8, Ct);
        await actions.AddAsync(ctx, 0, [added], Ct);
        Assert.Equal("add", await ActionAsync(server, seed.DevStream + "/Docs/added.txt"));

        // Delete a synced file and revert both opened files.
        await actions.DeleteAsync(ctx, 0, [seed.Utf8BomFile], Ct);
        Assert.Equal("delete", await ActionAsync(server, seed.Utf8BomFile));
        var moved = $"//{seed.DevClient}/Docs/crlf-moved.txt";
        await actions.RevertAsync(ctx, [seed.CrlfFile, moved, seed.Utf8BomFile], Ct);
        Assert.Null(await ActionAsync(server, seed.CrlfFile));
        Assert.Null(await ActionAsync(server, moved));
        Assert.Null(await ActionAsync(server, seed.Utf8BomFile));
        Assert.Contains(scopes, scope => scope is ChangeScope.Pending);
    }

    private static P4Context Context(P4TestServer server) => new(server.Port, server.User, server.ClientName, null);

    private static FileActionsService CreateService(P4TestServer server, IChangeNotifier notifier)
    {
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);
        return new FileActionsService(runner, notifier);
    }

    private static async Task<string?> ActionAsync(P4TestServer server, string depotFile)
    {
        var result = await server.RunP4Async(["-ztag", "-Mj", "fstat", depotFile], check: false, ct: Ct);
        return result.Records.FirstOrDefault()?.GetValueOrDefault("action");
    }

    private static async Task<int?> HaveRevAsync(P4TestServer server, string depotFile)
    {
        var result = await server.RunP4Async(["-ztag", "-Mj", "fstat", depotFile], check: false, ct: Ct);
        var value = result.Records.FirstOrDefault()?.GetValueOrDefault("haveRev");
        return value is null ? null : int.Parse(value);
    }
}
