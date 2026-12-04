using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Cache;
using Workspace.Core.Models;

namespace Workspace.Core.Tests.Cache;

public sealed class CacheTests : IDisposable
{
    private const string Port = "ssl:perforce:1666";
    private const string User = "alice";
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 14, 30, 15, 123, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "cache-" + Guid.NewGuid().ToString("N")[..12]);
    private readonly AppPaths _paths;

    public CacheTests()
    {
        _paths = AppPaths.Create(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task SetGet_RoundTripsModels()
    {
        var store = Store(Database());
        IReadOnlyList<ChangelistSummary> changes =
        [
            new(42, "alice", "alice-ws", Now, "Fix the thing\n\nDetails", ChangelistStatus.Submitted, false),
            new(43, "bob", "bob-ws", Now.AddHours(-1), "", ChangelistStatus.Shelved, true),
        ];
        var described = new SubmittedChangelist(changes[0], [new SubmittedFile("//d/a.cpp", 3, "edit", "text", "ABC", 12)]);

        await store.SetAsync("submitted:-:-", changes, Ct);
        await store.SetAsync("describe:-:42", described, Ct);

        Assert.Equivalent(changes, await store.GetAsync<IReadOnlyList<ChangelistSummary>>("submitted:-:-", Ct), strict: true);
        Assert.Equivalent(described, await store.GetAsync<SubmittedChangelist>("describe:-:42", Ct), strict: true);
    }

    [Fact]
    public async Task Get_MissingKey_ReturnsNull()
    {
        var store = Store(Database());

        Assert.Null(await store.GetAsync<ServerInfo>("info:-:-", Ct));
        Assert.Null(await store.GetFetchedAsync("info:-:-", Ct));
    }

    [Fact]
    public async Task Set_ReplacesValueAndStampsFetchedTime()
    {
        var time = new FixedTime(Now);
        var store = Store(Database(), time);

        await store.SetAsync("streams:-://s", (IReadOnlyList<StreamInfo>)[new("//s/main", "main", "mainline", null)], Ct);
        time.Now = Now.AddMinutes(5);
        await store.SetAsync("streams:-://s", (IReadOnlyList<StreamInfo>)[new("//s/dev", "dev", "development", "//s/main")], Ct);

        var streams = await store.GetAsync<IReadOnlyList<StreamInfo>>("streams:-://s", Ct);
        Assert.Equal("//s/dev", Assert.Single(streams!).Path);
        Assert.Equal(Now.AddMinutes(5), await store.GetFetchedAsync("streams:-://s", Ct));
    }

    [Fact]
    public async Task RemoveByPrefix_RemovesOnlyMatchingKeys()
    {
        var store = Store(Database());
        string[] keys = ["dirs:my_client://a", "dirs:my_client://b", "dirs:myXclient://a", "dirs:my%client://a", "pending:my_client:-"];
        foreach (var key in keys)
        {
            await store.SetAsync(key, key, Ct);
        }

        await store.RemoveByPrefixAsync("dirs:my_client:", Ct);

        Assert.Null(await store.GetAsync<string>("dirs:my_client://a", Ct));
        Assert.Null(await store.GetAsync<string>("dirs:my_client://b", Ct));
        foreach (var key in keys[2..])
        {
            Assert.Equal(key, await store.GetAsync<string>(key, Ct));
        }
    }

    [Fact]
    public void EveryModelRecord_IsRegisteredInJsonContext()
    {
        var models = typeof(FileState).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(FileState).Namespace && type.IsClass && type.IsPublic);

        Assert.All(models, type => Assert.NotNull(CoreJsonContext.Default.GetTypeInfo(type)));
    }

    [Fact]
    public async Task UnregisteredType_Throws()
    {
        var store = Store(Database());

        await Assert.ThrowsAsync<NotSupportedException>(() => store.SetAsync("x", new Unregistered(1), Ct));
    }

    [Fact]
    public async Task NoConnectionSelected_Throws()
    {
        var store = Store(new CacheDatabase(_paths, NullLogger<CacheDatabase>.Instance));

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetAsync<string>("x", Ct));
    }

    [Fact]
    public async Task UseConnection_OneFilePerPortAndUser()
    {
        var database = Database();
        var store = Store(database);
        await store.SetAsync("k", "alice's", Ct);

        database.UseConnection(Port, "bob");
        Assert.Null(await store.GetAsync<string>("k", Ct));
        await store.SetAsync("k", "bob's", Ct);

        database.UseConnection(Port, User);
        Assert.Equal("alice's", await store.GetAsync<string>("k", Ct));
        var hash = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(Port + "|" + User)));
        Assert.Equal(Path.Combine(_paths.CacheDirectory, hash + ".db"), database.FilePath);
        Assert.True(File.Exists(database.FilePath));
    }

    [Fact]
    public async Task CorruptFile_IsReplaced()
    {
        var database = Database();
        Directory.CreateDirectory(_paths.CacheDirectory);
        File.WriteAllText(database.FilePath!, "this is not a database, just some text that is long enough");
        var store = Store(database);

        await store.SetAsync("k", "v", Ct);

        Assert.Equal("v", await store.GetAsync<string>("k", Ct));
    }

    [Fact]
    public async Task FileFromOtherBuild_ClearsValuesKeepsSyncHistory()
    {
        var database = Database();
        await Store(database).SetAsync("k", "v", Ct);
        await new SyncHistoryStore(database).AddAsync(new SyncRecord("ws", 7, Now), Ct);
        using (var connection = new SqliteConnection("Data Source=" + database.FilePath))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        // A new instance is what the next app start (a new build) sees.
        var reopened = Database();

        Assert.Null(await Store(reopened).GetAsync<string>("k", Ct));
        Assert.Equal(new SyncRecord("ws", 7, Now), await new SyncHistoryStore(reopened).GetLatestAsync("ws", Ct));
    }

    [Fact]
    public async Task SyncHistory_LatestIsMostRecentByTimePerClient()
    {
        var history = new SyncHistoryStore(Database());

        await history.AddAsync(new SyncRecord("ws1", 100, Now), Ct);
        await history.AddAsync(new SyncRecord("ws1", 90, Now.AddMinutes(1)), Ct);
        await history.AddAsync(new SyncRecord("ws2", 200, Now.AddMinutes(2)), Ct);

        Assert.Equal(new SyncRecord("ws1", 90, Now.AddMinutes(1)), await history.GetLatestAsync("ws1", Ct));
        Assert.Equal(new SyncRecord("ws2", 200, Now.AddMinutes(2)), await history.GetLatestAsync("ws2", Ct));
        Assert.Null(await history.GetLatestAsync("ws3", Ct));
    }

    [Fact]
    public async Task ConcurrentReadsAndWrites_FromEightThreads_DoNotThrow()
    {
        const int Iterations = 100;
        var database = Database();
        var store = Store(database);
        var history = new SyncHistoryStore(database);

        var workers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var i = 0; i < Iterations; i++)
            {
                var key = $"w{worker}:k{i % 10}";
                await store.SetAsync(key, (IReadOnlyList<StreamInfo>)[new($"//s/{i}", "n", "dev", null)], Ct);
                Assert.NotNull(await store.GetAsync<IReadOnlyList<StreamInfo>>(key, Ct));
                Assert.NotNull(await store.GetFetchedAsync(key, Ct));
                await history.AddAsync(new SyncRecord("ws" + worker, i, Now.AddSeconds(i)), Ct);
                await history.GetLatestAsync("ws" + worker, Ct);
                await store.SetAsync($"r{worker}:k{i}", i, Ct);
                if (i % 25 == 0)
                {
                    await store.RemoveByPrefixAsync($"r{(worker + 1) % 8}:", Ct);
                }
            }
        }, Ct));
        await Task.WhenAll(workers);

        for (var worker = 0; worker < 8; worker++)
        {
            Assert.Equal(Iterations - 1, (await history.GetLatestAsync("ws" + worker, Ct))!.Change);
        }
    }

    private CacheDatabase Database()
    {
        var database = new CacheDatabase(_paths, NullLogger<CacheDatabase>.Instance);
        database.UseConnection(Port, User);
        return database;
    }

    private static SqliteCacheStore Store(CacheDatabase database, TimeProvider? time = null) =>
        new(database, time ?? new FixedTime(Now));

    public sealed record Unregistered(int Value);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
