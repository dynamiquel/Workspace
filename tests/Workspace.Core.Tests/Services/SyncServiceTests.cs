using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

public sealed class SyncServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "sync-" + Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SyncWorkspace_FromFixture_ReportsProgressAndRecordsTheSync()
    {
        var paths = AppPaths.Create(_root);
        var database = new CacheDatabase(paths, NullLogger<CacheDatabase>.Instance);
        database.UseConnection("localhost:1666", "bob");
        var service = new SyncService(
            new FixtureRunner("sync_full"), new SyncHistoryStore(database),
            new ChangeNotifier(NullLogger<ChangeNotifier>.Instance),
            new TestOptionsMonitor<P4Options>(new P4Options()), TimeProvider.System);
        var progress = new RecordingProgress<SyncProgress>();
        var ctx = new P4Context("localhost:1666", "bob", "bob-dev", null);

        var record = await service.SyncWorkspaceAsync(ctx, 12, progress, Ct);

        Assert.Equal(12, record.Change);
        var last = progress.Values[^1];
        Assert.NotNull(last.FilesTotal);
        Assert.NotNull(last.BytesTotal);
        Assert.Equal(last.FilesDone, last.FilesTotal);
        Assert.True(last.BytesDone > 0);
        var stored = await service.GetLastFullSyncAsync("bob-dev", Ct);
        Assert.NotNull(stored);
        Assert.Equal(record.Client, stored.Client);
        Assert.Equal(record.Change, stored.Change);
        Assert.True((stored.SyncedUtc - record.SyncedUtc).Duration() < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task SyncWorkspace_WritableFiles_ThrowsTheTypedException()
    {
        const string Local = "/ws/a.uasset";
        var service = NewService(new ClobberRunner(Local));
        var ctx = new P4Context("localhost:1666", "bob", "bob-dev", null);

        var error = await Assert.ThrowsAsync<WritableFilesException>(() =>
            service.SyncWorkspaceAsync(ctx, 12, new RecordingProgress<SyncProgress>(), Ct));

        Assert.Equal([Local], error.LocalPaths);
        Assert.Null(await service.GetLastFullSyncAsync("bob-dev", Ct));
    }

    [Fact]
    public async Task SyncWorkspace_FiveThousandRecords_FinishesWithTheFullCount()
    {
        var paths = AppPaths.Create(_root);
        var database = new CacheDatabase(paths, NullLogger<CacheDatabase>.Instance);
        database.UseConnection("localhost:1666", "bob");
        var service = new SyncService(
            new GeneratingRunner(5000), new SyncHistoryStore(database),
            new ChangeNotifier(NullLogger<ChangeNotifier>.Instance),
            new TestOptionsMonitor<P4Options>(new P4Options()), TimeProvider.System);
        var progress = new RecordingProgress<SyncProgress>();
        var ctx = new P4Context("localhost:1666", "bob", "bob-dev", null);

        var record = await service.SyncWorkspaceAsync(ctx, 12, progress, CancellationToken.None);

        Assert.Equal(5000, progress.Values[^1].FilesDone);
        Assert.Equal(5000, progress.Values[^1].FilesTotal);
        Assert.Equal(5000, progress.Values[^1].BytesDone);
        Assert.Equal(12, record.Change);
    }

    [IntegrationFact]
    public async Task SyncWorkspace_RealServer_ForceSyncsWritableFiles()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var service = NewService(CreateRunner(server));
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);
        var local = seed.DevLocalPath(seed.OutdatedFile);
        File.SetAttributes(local, FileAttributes.Normal);

        var head = await service.GetHeadChangeAsync(ctx, Ct);
        var error = await Assert.ThrowsAsync<WritableFilesException>(() =>
            service.SyncWorkspaceAsync(ctx, head, new RecordingProgress<SyncProgress>(), Ct));
        Assert.Contains(error.LocalPaths, path => string.Equals(path, local, StringComparison.OrdinalIgnoreCase));
        Assert.Null(await service.GetLastFullSyncAsync(seed.DevClient, Ct));

        var record = await service.ForceSyncWritableFilesAsync(
            ctx, head, error.LocalPaths, new RecordingProgress<SyncProgress>(), Ct);

        Assert.Equal(head, record.Change);
        Assert.Equal("class C { int x; }", File.ReadAllText(local).TrimEnd());
        var stored = await service.GetLastFullSyncAsync(seed.DevClient, Ct);
        Assert.NotNull(stored);
        Assert.Equal(head, stored.Change);
    }

    [IntegrationFact]
    public async Task SyncWorkspace_RealServer_RecordsOnlyTheFullSync()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var paths = AppPaths.Create(_root);
        var database = new CacheDatabase(paths, NullLogger<CacheDatabase>.Instance);
        database.UseConnection(server.Port, server.User);
        var service = new SyncService(
            CreateRunner(server), new SyncHistoryStore(database),
            new ChangeNotifier(NullLogger<ChangeNotifier>.Instance),
            new TestOptionsMonitor<P4Options>(new P4Options { P4Path = server.P4Path }),
            TimeProvider.System);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);

        var head = await service.GetHeadChangeAsync(ctx, Ct);
        Assert.True(head >= seed.InitialChange);
        var record = await service.SyncWorkspaceAsync(ctx, head, new RecordingProgress<SyncProgress>(), Ct);
        Assert.Equal(head, record.Change);
        var stored = await service.GetLastFullSyncAsync(seed.DevClient, Ct);
        Assert.NotNull(stored);
        Assert.Equal(record.Change, stored.Change);

        var actions = new FileActionsService(CreateRunner(server), new ChangeNotifier(NullLogger<ChangeNotifier>.Instance));
        await actions.SyncPathsAsync(ctx, [seed.HistoryFile + "#head"], null, Ct);
        var afterPartial = await service.GetLastFullSyncAsync(seed.DevClient, Ct);
        Assert.NotNull(afterPartial);
        Assert.Equal(record.Change, afterPartial.Change);
        Assert.Equal(stored.SyncedUtc, afterPartial.SyncedUtc);

        var approx = await service.GetApproxHaveChangeAsync(ctx, Ct);
        Assert.NotNull(approx);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private SyncService NewService(IP4Runner runner)
    {
        var paths = AppPaths.Create(_root);
        var database = new CacheDatabase(paths, NullLogger<CacheDatabase>.Instance);
        database.UseConnection("localhost:1666", "bob");
        return new SyncService(
            runner, new SyncHistoryStore(database), new ChangeNotifier(NullLogger<ChangeNotifier>.Instance),
            new TestOptionsMonitor<P4Options>(new P4Options()), TimeProvider.System);
    }

    private static P4Runner CreateRunner(P4TestServer server) =>
        new(new TestOptionsMonitor<P4Options>(new P4Options
            {
                P4Path = server.P4Path,
                Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase),
            }),
            new RecordingCommandLog(), TimeProvider.System, NullLogger<P4Runner>.Instance);

    private sealed class RecordingProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = [];

        public void Report(T value) => Values.Add(value);
    }

    private sealed class FixtureRunner(string fixture) : IP4Runner
    {
        public async IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            foreach (var output in Fixtures.Parse(fixture))
            {
                yield return output;
            }
        }

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true) =>
            throw new NotSupportedException();
    }

    private sealed class ClobberRunner(string localPath) : IP4Runner
    {
        public async IAsyncEnumerable<P4Output> StreamAsync(
            P4Context ctx, P4Command cmd, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new P4MessageOutput(new P4Message(
                P4Severity.Failed, $"Can't clobber writable file {localPath}\n", 17));
        }

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true) =>
            throw new NotSupportedException();
    }

    private sealed class GeneratingRunner(int count) : IP4Runner
    {
        public async IAsyncEnumerable<P4Output> StreamAsync(
            P4Context ctx, P4Command cmd, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            for (var index = 0; index < count; index++)
            {
                var fields = new Dictionary<string, string>
                {
                    ["depotFile"] = $"//demo/Dev/Bulk/file{index}.txt",
                    ["fileSize"] = "1",
                };
                if (index == 0)
                {
                    fields["totalFileCount"] = count.ToString(CultureInfo.InvariantCulture);
                    fields["totalFileSize"] = count.ToString(CultureInfo.InvariantCulture);
                }

                yield return new P4RecordOutput(new P4Record(fields));
            }
        }

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true) =>
            throw new NotSupportedException();
    }
}
