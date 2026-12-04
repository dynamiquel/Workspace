using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class ReconcileServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Preview_FindsALocalEdit_AndReconcileOpensOnlyTheSelectedFile()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var notifier = new ChangeNotifier(NullLogger<ChangeNotifier>.Instance);
        var scopes = new List<ChangeScope>();
        notifier.Changed += (_, scope) => scopes.Add(scope);
        var service = new ReconcileService(CreateRunner(server), notifier);
        var ctx = new P4Context(server.Port, server.User, seed.DevClient, null);

        // The working copy is read-only until opened; reconcile wants an unopened file.
        var changed = seed.DevLocalPath(seed.Utf8BomFile);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(changed, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await File.WriteAllTextAsync(changed, "locally changed\n", Encoding.UTF8, Ct);
        var preview = await service.PreviewAsync(ctx, 0, $"//{seed.DevClient}/Docs", seed.DevClientRoot, Ct);
        var entry = Assert.Single(preview, item => item.DepotPath == seed.Utf8BomFile);
        Assert.Equal("edit", entry.Action);
        Assert.Equal($"//{seed.DevClient}/Docs/bom.txt", entry.ClientPath);

        await service.ReconcileAsync(ctx, 0, [entry], Ct);

        Assert.Contains(scopes, scope => scope is ChangeScope.Files { DepotPaths.Count: 1 });
        var state = await server.RunP4Async(["-ztag", "-Mj", "fstat", seed.Utf8BomFile], ct: Ct);
        Assert.Equal("edit", state.Records[0]["action"]);
        Assert.Equal("default", state.Records[0]["change"]);
    }

    private static P4Runner CreateRunner(P4TestServer server)
    {
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        return new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                            NullLogger<P4Runner>.Instance);
    }
}
