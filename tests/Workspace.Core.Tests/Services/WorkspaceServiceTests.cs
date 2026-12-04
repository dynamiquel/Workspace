using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed partial class WorkspaceServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>, IDisposable
{
    private readonly RecordingCommandLog _log = new();
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "ws-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }

    [IntegrationFact]
    public async Task GetMyClients_ListsTheUsersClientsSortedAndCachesThem()
    {
        var service = CreateService();
        var ctx = Context();
        Assert.Null(await service.GetCachedClientsAsync(ctx, Ct));

        var clients = await service.GetMyClientsAsync(ctx, Ct);

        Assert.Contains(clients, c => c.Name == fixture.Seed.DevClient && c.Stream == fixture.Seed.DevStream);
        Assert.Contains(clients, c => c.Name == fixture.Seed.MainClient && c.Stream == fixture.Seed.MainStream);
        Assert.DoesNotContain(clients, c => c.Name == fixture.Seed.OtherClient);
        Assert.Equal(clients.Select(c => c.Name).Order(StringComparer.OrdinalIgnoreCase), clients.Select(c => c.Name));
        Assert.Equivalent(clients, await service.GetCachedClientsAsync(ctx, Ct), strict: true);
        Assert.Single(_log.Started);
    }

    [IntegrationFact]
    public async Task GetStreams_ListsTheDepotsStreamsAndCachesThem()
    {
        var service = CreateService();
        var depot = WorkspaceService.StreamDepot(fixture.Seed.DevStream)!;

        var streams = await service.GetStreamsAsync(Context(), depot, Ct);

        Assert.Equal([fixture.Seed.DevStream, fixture.Seed.MainStream], streams.Select(s => s.Path).Order(StringComparer.Ordinal));
        Assert.Equal(fixture.Seed.MainStream, streams.Single(s => s.Path == fixture.Seed.DevStream).Parent);
        Assert.Equivalent(streams, await service.GetCachedStreamsAsync(Context(), depot, Ct), strict: true);
    }

    [IntegrationFact]
    public async Task SwitchStream_CleanWorkspace_ChangesTheClientsStream()
    {
        var client = "tester-switch-" + Guid.NewGuid().ToString("N")[..8];
        await CreateClientAsync(client, fixture.Seed.MainStream);
        var service = CreateService();
        var ctx = Context() with { Client = client };

        await service.SwitchStreamAsync(ctx, fixture.Seed.DevStream, Ct);

        Assert.Equal(fixture.Seed.DevStream, (await service.GetClientAsync(ctx, Ct)).Stream);
        Assert.Contains(_log.Started, s => s.Command is { Name: "switch", Directory: not null });

        // The overload with the root skips the 'client -o'.
        var root = Path.Combine(fixture.Server.RootDirectory, client);
        var before = _log.Started.Count;
        await service.SwitchStreamAsync(ctx, fixture.Seed.MainStream, root, Ct);
        Assert.Equal(before + 1, _log.Started.Count);
        Assert.Equal(fixture.Seed.MainStream, (await service.GetClientAsync(ctx, Ct)).Stream);
    }

    [IntegrationFact]
    public async Task SwitchStream_OpenedFiles_FailsWithTheServerMessage()
    {
        var service = CreateService();

        var error = await Assert.ThrowsAsync<P4Exception>(() => service.SwitchStreamAsync(Context(), fixture.Seed.MainStream, Ct));

        Assert.StartsWith("Can't switch while files are open", error.Message, StringComparison.Ordinal);
        Assert.Equal(fixture.Seed.DevStream, (await service.GetClientAsync(Context(), Ct)).Stream);
    }

    [Fact]
    public async Task SwitchStream_NoClient_Throws()
    {
        var service = new WorkspaceService(new NoRunner(), new NoCache(), NullLogger<WorkspaceService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SwitchStreamAsync(new P4Context("p", "u", null, null), "//demo/Main", Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SwitchStreamAsync(new P4Context("p", "u", null, null), "//demo/Main", "/ws", Ct));
    }

    [Theory]
    [InlineData("//demo/Dev", "//demo")]
    [InlineData("//demo/Dev/Sub", "//demo")]
    [InlineData("//demo", null)]
    [InlineData("demo/Dev", null)]
    [InlineData(null, null)]
    public void StreamDepot_TakesTheFirstPathComponent(string? stream, string? depot) =>
        Assert.Equal(depot, WorkspaceService.StreamDepot(stream));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private P4Context Context() => new(fixture.Server.Port, fixture.Server.User, fixture.Server.ClientName, null);

    private WorkspaceService CreateService()
    {
        var server = fixture.Server;
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), _log, TimeProvider.System, NullLogger<P4Runner>.Instance);
        var database = new CacheDatabase(AppPaths.Create(_dataRoot), NullLogger<CacheDatabase>.Instance);
        database.UseConnection(server.Port, server.User);
        return new WorkspaceService(runner, new SqliteCacheStore(database, TimeProvider.System), NullLogger<WorkspaceService>.Instance);
    }

    private async Task CreateClientAsync(string client, string stream)
    {
        var server = fixture.Server;
        var root = Path.Combine(server.RootDirectory, client);
        Directory.CreateDirectory(root);
        var spec = (await server.RunP4Async(["client", "-S", stream, "-o", client], client: client, ct: Ct)).Stdout;
        spec = RootLine().Replace(spec, "Root:\t" + root);
        await server.RunP4Async(["client", "-i"], stdin: spec, client: client, ct: Ct);
    }

    [GeneratedRegex(@"^Root:\t.*$", RegexOptions.Multiline)]
    private static partial Regex RootLine();

    private sealed class NoRunner : IP4Runner
    {
        public IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, CancellationToken ct) => throw new NotSupportedException();

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true) =>
            throw new NotSupportedException();
    }

    private sealed class NoCache : ICacheStore
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken ct) => throw new NotSupportedException();

        public Task SetAsync<T>(string key, T value, CancellationToken ct) => throw new NotSupportedException();

        public Task<DateTimeOffset?> GetFetchedAsync(string key, CancellationToken ct) => throw new NotSupportedException();

        public Task RemoveByPrefixAsync(string prefix, CancellationToken ct) => throw new NotSupportedException();
    }
}
