using System.Collections.Concurrent;
using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeFileStatusService : IFileStatusService
{
    public IReadOnlyList<DepotEntry> Entries { get; set; } = [];

    public Dictionary<string, IReadOnlyList<DepotEntry>> EntriesByDir { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<FileState> States { get; set; } = [];

    public IReadOnlyList<DepotEntry>? CachedEntries { get; set; }

    public ConcurrentQueue<string> Dirs { get; } = new();

    public TaskCompletionSource? Gate { get; set; }

    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        ListDepotChildrenAsync(ctx, clientDirPath, "", new ClientViewMapper(ctx.Client ?? "client", [], true), ct);

    public async Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, CancellationToken ct)
    {
        Dirs.Enqueue(clientDirPath);
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(ct);
        }

        var entries = EntriesByDir.TryGetValue(clientDirPath, out var byDir) ? byDir : Entries;
        return Failure is { } e ? throw e : entries;
    }

    public Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct) =>
        Task.FromResult(States);

    public Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, string clientRoot, CancellationToken ct) =>
        Task.FromResult(States);

    public Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        Task.FromResult(States);

    public Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, string clientRoot, CancellationToken ct) =>
        Task.FromResult(States);

    public Task<IReadOnlyList<DepotEntry>?> GetCachedDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        Task.FromResult(CachedEntries);

    public Task<IReadOnlyList<FileState>?> GetCachedFstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FileState>?>(States);
}
