using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class FileStatusServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>, IDisposable
{
    private readonly RecordingCommandLog _log = new();
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "status-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ListDepotChildren_Root_ShowsMappedFoldersIncludingTheImportAndHidesExcludedOnes()
    {
        var (service, workspaces) = CreateServices();
        var ctx = Context();
        var client = await workspaces.GetClientAsync(ctx, Ct);
        var mapper = Mapper(client);

        var entries = await service.ListDepotChildrenAsync(ctx, $"//{client.Name}", client.Root, mapper, Ct);

        Assert.Equal(["Bin", "Docs", "Shared", "Source"], entries.Select(entry => entry.Name));
        Assert.All(entries, entry => Assert.Equal(DepotEntryKind.Folder, entry.Kind));
        Assert.DoesNotContain(entries, entry => entry.Name == "Intermediate");
        var shared = Assert.Single(entries, entry => entry.Name == "Shared");
        Assert.Equal("//demo/Main/Shared", shared.DepotPath);
        Assert.Equal($"//{client.Name}/Shared", shared.ClientPath);
    }

    [IntegrationFact]
    public async Task ListDepotChildren_Folder_ReturnsStatusForEveryFileState()
    {
        var (service, workspaces) = CreateServices();
        var ctx = Context();
        var client = await workspaces.GetClientAsync(ctx, Ct);
        var mapper = Mapper(client);

        var entries = await service.ListDepotChildrenAsync(ctx, $"//{client.Name}/Source", client.Root, mapper, Ct);

        Assert.Equal(["Sub", "A.cpp", "B.h"], entries.Select(entry => entry.Name));
        var a = entries.Single(entry => entry.Name == "A.cpp").State!;
        Assert.Equal("edit", a.OpenAction);
        Assert.Equal(fixture.Seed.PendingChange, a.OpenChange);
        Assert.Equal(a.HeadRev, a.HaveRev);
        var b = entries.Single(entry => entry.Name == "B.h").State!;
        Assert.Contains("other@other-dev", b.OtherOpenedBy);
    }

    [IntegrationFact]
    public async Task ListDepotChildren_BinaryFolder_ReportsTheLockAndTheEscapedName()
    {
        var (service, workspaces) = CreateServices();
        var ctx = Context();
        var client = await workspaces.GetClientAsync(ctx, Ct);
        var mapper = Mapper(client);

        var bin = await service.ListDepotChildrenAsync(ctx, $"//{client.Name}/Bin", client.Root, mapper, Ct);
        var docs = await service.ListDepotChildrenAsync(ctx, $"//{client.Name}/Docs", client.Root, mapper, Ct);

        Assert.True(Assert.Single(bin).State!.LockedByOther);
        Assert.Contains(docs, entry => entry.Name == "odd@name#1.txt");
    }

    [IntegrationFact]
    public async Task ListDepotChildren_UsesOneDirsAndOneFstatAndServesTheCachedCopy()
    {
        var (service, workspaces) = CreateServices();
        var ctx = Context();
        var client = await workspaces.GetClientAsync(ctx, Ct);
        var mapper = Mapper(client);
        var path = $"//{client.Name}/Docs";
        _log.Started.Clear();

        var fresh = await service.ListDepotChildrenAsync(ctx, path, client.Root, mapper, Ct);
        var commands = _log.Started.Select(started => started.Command.Name).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(["dirs", "fstat"], commands);
        Assert.Equivalent(fresh, await service.GetCachedDepotChildrenAsync(ctx, path, Ct), strict: true);
    }

    private P4Context Context() => new(fixture.Server.Port, fixture.Server.User, fixture.Server.ClientName, null);

    private static ClientViewMapper Mapper(ClientInfo client) => new(client.Name, client.ViewLines, caseSensitive: true);

    private (FileStatusService Status, WorkspaceService Workspaces) CreateServices()
    {
        var server = fixture.Server;
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), _log, TimeProvider.System, NullLogger<P4Runner>.Instance);
        var database = new CacheDatabase(AppPaths.Create(_dataRoot), NullLogger<CacheDatabase>.Instance);
        database.UseConnection(server.Port, server.User);
        var cache = new SqliteCacheStore(database, TimeProvider.System);
        return (new FileStatusService(runner, cache, NullLogger<FileStatusService>.Instance),
                new WorkspaceService(runner, cache, NullLogger<WorkspaceService>.Instance));
    }
}
