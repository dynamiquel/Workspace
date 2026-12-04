using System.Collections.Concurrent;
using System.Text;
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

[Trait("Category", "Integration")]
public sealed class ShelfMatchServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "shelf-" + Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [IntegrationFact]
    public async Task ComputeAsync_SeedData_ReportsMatchesDiffersNotOpenedAndNotShelved()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);
        var runner = new P4Runner(
            new TestOptionsMonitor<P4Options>(new P4Options
            {
                P4Path = server.P4Path,
                Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase),
            }),
            new RecordingCommandLog(), TimeProvider.System, NullLogger<P4Runner>.Instance);
        var paths = AppPaths.Create(_root);
        Directory.CreateDirectory(paths.TempDirectory);
        var content = new ContentService(runner, paths);
        var changelists = new ChangelistService(
            runner, new ChangeNotifier(NullLogger<ChangeNotifier>.Instance), new MemoryCacheStore(), TimeProvider.System,
            NullLogger<ChangelistService>.Instance);
        var service = new ShelfMatchService(content, NullLogger<ShelfMatchService>.Instance);

        var change = await changelists.CreateAsync(ctx, "Shelf matching", Ct);
        await server.RunP4Async(
            ["edit", "-c", change.ToString(), seed.CrlfFile, seed.Utf16File, seed.Utf8BomFile],
            ct: Ct);
        await server.RunP4Async(["delete", "-c", change.ToString(), seed.OutdatedFile], ct: Ct);

        var binaryLocal = Path.Combine(seed.DevClientRoot, "Bin", "shelf.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(binaryLocal)!);
        await File.WriteAllBytesAsync(binaryLocal, [0x00, 0x01, 0x02, 0x03], Ct);
        await server.RunP4Async(["add", "-t", "binary", "-c", change.ToString(), binaryLocal], ct: Ct);

        await server.RunP4Async(
            ["edit", "-c", change.ToString(), seed.OddNameFile], ct: Ct);
        await changelists.ShelveAsync(ctx, change, depotPaths: null, Ct);

        var files = await changelists.GetPendingFilesAsync(ctx, change, Ct);
        var matches = await service.ComputeAsync(ctx, files, Ct);

        Assert.Equal(ShelfMatch.Matches, matches[seed.CrlfFile]);
        Assert.Equal(ShelfMatch.Matches, matches[seed.Utf16File]);
        Assert.Equal(ShelfMatch.Matches, matches[seed.Utf8BomFile]);
        Assert.Equal(ShelfMatch.Matches, matches[seed.OddNameFile]);
        Assert.Equal(ShelfMatch.Matches, matches[seed.OutdatedFile]);
        var binaryPath = files.Shelved.Single(file => file.DepotPath.EndsWith("/Bin/shelf.bin", StringComparison.Ordinal)).DepotPath;
        Assert.Equal(ShelfMatch.Matches, matches[binaryPath]);

        await File.WriteAllBytesAsync(
            Path.Combine(seed.DevClientRoot, "Docs", "crlf.txt"),
            Encoding.ASCII.GetBytes("line one\r\nline two changed\r\n"), Ct);
        await File.WriteAllBytesAsync(binaryLocal, [0x00, 0x09, 0x02, 0x03], Ct);
        files = await changelists.GetPendingFilesAsync(ctx, change, Ct);
        matches = await service.ComputeAsync(ctx, files, Ct);
        Assert.Equal(ShelfMatch.Differs, matches[seed.CrlfFile]);
        Assert.Equal(ShelfMatch.Differs, matches[binaryPath]);

        // Reverting an opened file leaves its shelf entry, so it becomes "not opened".
        await server.RunP4Async(["revert", "-c", change.ToString(), seed.Utf8BomFile], ct: Ct);
        files = await changelists.GetPendingFilesAsync(ctx, change, Ct);
        matches = await service.ComputeAsync(ctx, files, Ct);
        Assert.Equal(ShelfMatch.NotOpened, matches[seed.Utf8BomFile]);

        // An opened file that was never shelved is "not shelved".
        await server.RunP4Async(["edit", "-c", change.ToString(), seed.SharedFile], ct: Ct);
        files = await changelists.GetPendingFilesAsync(ctx, change, Ct);
        matches = await service.ComputeAsync(ctx, files, Ct);
        Assert.Equal(ShelfMatch.NotShelved, matches[seed.SharedFile]);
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
