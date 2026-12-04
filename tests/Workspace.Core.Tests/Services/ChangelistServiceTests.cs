using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class ChangelistServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task GetPending_SeedData_GroupsOpenedAndShelvedFiles()
    {
        var (service, ctx) = CreateService(fixture.Server);

        var pending = await service.GetPendingAsync(ctx, allMyClients: false, Ct);
        var numbered = Assert.Single(pending, item => item.Summary.Number == fixture.Seed.PendingChange);

        Assert.Equal(2, numbered.OpenedCount);
        Assert.Equal(2, numbered.ShelvedCount);
        Assert.True(numbered.Summary.HasShelvedFiles);
        Assert.Equal("Pending work\n\nSecond line of the description", numbered.Summary.Description);

        var @default = Assert.Single(pending, item => item.Summary.Number == 0);
        Assert.Equal(1, @default.OpenedCount);
        Assert.True(@default.AnyNeedsResolve);

        var files = await service.GetPendingFilesAsync(ctx, fixture.Seed.PendingChange, Ct);
        Assert.Equal(2, files.Opened.Count);
        Assert.Equal(2, files.Shelved.Count);
        Assert.Equal(["//demo/Dev/Source/A.cpp", "//demo/Dev/Source/B.h"],
                     files.Shelved.Select(file => file.DepotPath).Order(StringComparer.Ordinal));
        Assert.All(files.Shelved, file => Assert.NotNull(file.Digest));

        var defaultFiles = await service.GetPendingFilesAsync(ctx, 0, Ct);
        var unresolved = Assert.Single(defaultFiles.Opened, file => file.DepotPath == fixture.Seed.UnresolvedFile);
        Assert.True(unresolved.NeedsResolve);
        Assert.Empty(defaultFiles.Shelved);

        var cached = await service.GetCachedPendingAsync(ctx, allMyClients: false, Ct);
        Assert.NotNull(cached);
        Assert.Contains(cached, item => item.Summary.Number == fixture.Seed.PendingChange);

        var summaries = await service.GetPendingSummariesAsync(ctx, Ct);
        Assert.Equal(0, summaries[0].Number);
        Assert.Contains(summaries, summary => summary.Number == fixture.Seed.PendingChange);
        Assert.Equal(summaries.Skip(1).Select(s => s.Number).OrderDescending(), summaries.Skip(1).Select(s => s.Number));
    }

    [IntegrationFact]
    public async Task Submitted_SeedData_ListsAndDescribes()
    {
        var (service, ctx) = CreateService(fixture.Server);

        var page = await service.GetSubmittedAsync(ctx, null, null, 5, Ct);
        Assert.NotEmpty(page);
        Assert.True(page[0].Number >= page[^1].Number);

        var submitted = await service.DescribeSubmittedAsync(ctx, fixture.Seed.InitialChange, Ct);
        Assert.Equal(fixture.Seed.InitialChange, submitted.Summary.Number);
        Assert.Equal(ChangelistStatus.Submitted, submitted.Summary.Status);
        Assert.Contains(submitted.Files, file => file.DepotPath == fixture.Seed.HistoryFile);
    }

    [IntegrationFact]
    public async Task WriteMethods_CreateEditShelveUnshelveSubmitRevertDelete()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var notifier = new ChangeNotifier(NullLogger<ChangeNotifier>.Instance);
        var (service, ctx) = CreateService(server, notifier);

        var change = await service.CreateAsync(ctx, "Integration write methods", Ct);
        Assert.True(change > seed.PendingChange);
        var files = await service.GetPendingFilesAsync(ctx, change, Ct);
        Assert.Empty(files.Opened);

        await service.SetDescriptionAsync(ctx, change, "Updated description", Ct);
        files = await service.GetPendingFilesAsync(ctx, change, Ct);
        Assert.Equal("Updated description", files.Summary.Description);

        // Move the unresolved default file into this CL, so Submit must refuse it before the server does.
        await service.ReopenAsync(ctx, change, [seed.UnresolvedFile], Ct);
        files = await service.GetPendingFilesAsync(ctx, change, Ct);
        Assert.Contains(files.Opened, file => file.DepotPath == seed.UnresolvedFile && file.NeedsResolve);

        var unresolved = await Assert.ThrowsAsync<P4Exception>(() => service.SubmitAsync(ctx, change, Ct));
        Assert.Contains(seed.UnresolvedFile, unresolved.Message, StringComparison.Ordinal);

        await service.RevertAsync(ctx, change, [seed.UnresolvedFile], unchangedOnly: false, Ct);
        await server.RunP4Async(["edit", "-c", change.ToString(), seed.CrlfFile], ct: Ct);
        await File.WriteAllTextAsync(
            Path.Combine(seed.DevClientRoot, "Docs", "crlf.txt"), "changed\r\nline two\r\n", new UTF8Encoding(false), Ct);

        await service.ShelveAsync(ctx, change, depotPaths: null, Ct);
        files = await service.GetPendingFilesAsync(ctx, change, Ct);
        Assert.Contains(files.Shelved, file => file.DepotPath == seed.CrlfFile);
        await Assert.ThrowsAsync<ShelvedFilesExistException>(() => service.SubmitAsync(ctx, change, Ct));

        await service.DeleteShelfAsync(ctx, change, depotPaths: null, Ct);
        await service.SubmitAsync(ctx, change, Ct);
        var submitted = await service.DescribeSubmittedAsync(ctx, change, Ct);
        Assert.Equal(change, submitted.Summary.Number);
        Assert.Contains(submitted.Files, file => file.DepotPath == seed.CrlfFile);

        // A second describe comes from the cache and still carries the same file list.
        var cached = await service.DescribeSubmittedAsync(ctx, change, Ct);
        Assert.Equal(submitted.Files.Select(file => file.DepotPath), cached.Files.Select(file => file.DepotPath));

        // Unshelve into another CL, then delete an empty CL.
        var source = await service.CreateAsync(ctx, "Shelf source", Ct);
        await server.RunP4Async(["edit", "-c", source.ToString(), seed.Utf8BomFile], ct: Ct);
        await File.WriteAllTextAsync(Path.Combine(seed.DevClientRoot, "Docs", "bom.txt"), "bom changed\n", new UTF8Encoding(false), Ct);
        await service.ShelveAsync(ctx, source, depotPaths: null, Ct);
        var target = await service.CreateAsync(ctx, "Shelf target", Ct);
        await service.UnshelveAsync(ctx, source, target, depotPaths: null, Ct);
        var targetFiles = await service.GetPendingFilesAsync(ctx, target, Ct);
        Assert.Contains(targetFiles.Opened, file => file.DepotPath == seed.Utf8BomFile);

        await service.RevertAsync(ctx, target, depotPaths: null, unchangedOnly: false, Ct);
        await service.RevertAsync(ctx, source, depotPaths: null, unchangedOnly: false, Ct);
        await service.DeleteShelfAsync(ctx, source, depotPaths: null, Ct);
        await service.DeleteAsync(ctx, source, Ct);
        await service.DeleteAsync(ctx, target, Ct);

        var remaining = await service.GetPendingAsync(ctx, allMyClients: false, Ct);
        Assert.DoesNotContain(remaining, item => item.Summary.Number == source || item.Summary.Number == target);
    }

    [Fact]
    public void GroupPending_Fixtures_GroupsByChangeAndAddsDefault()
    {
        var changes = Fixtures.Records("changes_pending_client").Select(RecordMappers.ToChangelistSummary).ToList();
        var client = "tester-dev";
        var opened = Fixtures.Records("fstat_opened_full")
            .Select(record => RecordMappers.ToFileState(record, client, "/ws"))
            .ToList();
        var shelved = new Dictionary<int, IReadOnlyList<ShelvedFile>>
        {
            [9] = [.. Fixtures.Records("describe_shelved").SelectMany(RecordMappers.ToShelvedFiles)],
        };

        var pending = ChangelistService.GroupPending(
            new P4Context("ssl:p4:1666", "tester", client, null), changes, opened, shelved, DateTimeOffset.UnixEpoch);

        Assert.Equal([0, 9], pending.Select(item => item.Summary.Number));
        Assert.Equal(1, pending[0].OpenedCount);
        Assert.True(pending[0].AnyNeedsResolve);
        Assert.Equal(2, pending[1].OpenedCount);
        Assert.Equal(2, pending[1].ShelvedCount);
        Assert.True(pending[1].Summary.HasShelvedFiles);
    }

    private static (ChangelistService Service, P4Context Context) CreateService(
        P4TestServer server, IChangeNotifier? notifier = null)
    {
        var options = new P4Options
        {
            P4Path = server.P4Path,
            Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase),
        };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);
        var service = new ChangelistService(
            runner,
            notifier ?? new ChangeNotifier(NullLogger<ChangeNotifier>.Instance),
            new MemoryCacheStore(),
            TimeProvider.System,
            NullLogger<ChangelistService>.Instance);
        return (service, new P4Context(server.Port, server.User, server.ClientName, null));
    }

    private sealed class MemoryCacheStore : ICacheStore
    {
        private readonly ConcurrentDictionary<string, object?> _values = new(StringComparer.Ordinal);

        public Task<T?> GetAsync<T>(string key, CancellationToken ct) =>
            Task.FromResult(_values.TryGetValue(key, out var value) && value is T typed ? typed : default);

        public Task SetAsync<T>(string key, T value, CancellationToken ct)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }

        public Task<DateTimeOffset?> GetFetchedAsync(string key, CancellationToken ct) => Task.FromResult<DateTimeOffset?>(null);

        public Task RemoveByPrefixAsync(string prefix, CancellationToken ct)
        {
            foreach (var key in _values.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                _values.TryRemove(key, out _);
            }

            return Task.CompletedTask;
        }
    }
}
