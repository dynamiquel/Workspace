using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Mapping;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>
/// One folder level at a time by client syntax. <c>dirs</c> returns depot paths, so the client
/// view translates them back; <c>fstat</c> supplies the file states. Cache-first: the last result is returned by
/// the <c>GetCached*</c> members while a fresh query runs.
/// </summary>
public sealed class FileStatusService(IP4Runner runner, ICacheStore cache, ILogger<FileStatusService> logger) : IFileStatusService
{
    public Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        ListDepotChildrenCoreAsync(ctx, clientDirPath, clientRoot: null, mapper: null, ct);

    public Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, CancellationToken ct) =>
        ListDepotChildrenCoreAsync(ctx, clientDirPath, clientRoot, mapper, ct);

    public Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct) =>
        FstatAsync(ctx, paths, clientRoot: "", ct);

    public async Task<IReadOnlyList<FileState>> FstatAsync(
        P4Context ctx, IReadOnlyList<string> paths, string clientRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.Fstat(paths), ct).ConfigureAwait(false);
        return [.. result.Records.Select(record => ToState(record, ctx, P4Path.Parent(paths[0]), clientRoot))];
    }

    public Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        FstatDirCoreAsync(ctx, clientDirPath, clientRoot: null, ct);

    public Task<IReadOnlyList<FileState>> FstatDirAsync(
        P4Context ctx, string clientDirPath, string clientRoot, CancellationToken ct) =>
        FstatDirCoreAsync(ctx, clientDirPath, clientRoot, ct);

    public Task<IReadOnlyList<DepotEntry>?> GetCachedDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return cache.TryGetAsync<IReadOnlyList<DepotEntry>>(EntriesKey(ctx, clientDirPath), logger, ct);
    }

    public Task<IReadOnlyList<FileState>?> GetCachedFstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return cache.TryGetAsync<IReadOnlyList<FileState>>(StatesKey(ctx, clientDirPath), logger, ct);
    }

    private async Task<IReadOnlyList<DepotEntry>> ListDepotChildrenCoreAsync(
        P4Context ctx, string clientDirPath, string? clientRoot, ClientViewMapper? mapper, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(clientDirPath);

        // Both queries are the same folder level; run them together so an expand costs one round trip in wall time.
        var dirsTask = runner.RunAsync(ctx, P4Commands.Dirs(clientDirPath), ct);
        var filesTask = runner.RunAsync(ctx, P4Commands.FstatDir(clientDirPath), ct);
        await Task.WhenAll(dirsTask, filesTask).ConfigureAwait(false);

        var entries = new List<DepotEntry>();
        foreach (var record in (await dirsTask.ConfigureAwait(false)).Records)
        {
            if (ToFolder(record, ctx, clientDirPath, mapper) is { } folder)
            {
                entries.Add(folder);
            }
        }

        foreach (var record in (await filesTask.ConfigureAwait(false)).Records)
        {
            var state = ToState(record, ctx, clientDirPath, clientRoot);
            if (IsHiddenAtHead(state))
            {
                continue;
            }

            entries.Add(RecordMappers.ToFileEntry(state, clientDirPath));
        }

        Sort(entries);
        IReadOnlyList<DepotEntry> snapshot = entries;
        await cache.TrySetAsync(EntriesKey(ctx, clientDirPath), snapshot, logger, ct).ConfigureAwait(false);
        return snapshot;
    }

    private async Task<IReadOnlyList<FileState>> FstatDirCoreAsync(
        P4Context ctx, string clientDirPath, string? clientRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(clientDirPath);
        var result = await runner.RunAsync(ctx, P4Commands.FstatDir(clientDirPath), ct).ConfigureAwait(false);
        IReadOnlyList<FileState> states = [.. result.Records.Select(record => ToState(record, ctx, clientDirPath, clientRoot))];
        await cache.TrySetAsync(StatesKey(ctx, clientDirPath), states, logger, ct).ConfigureAwait(false);
        return states;
    }

    // dirs returns depot syntax, including imports. Map through the view when we have one; otherwise a path
    // already in client syntax is kept and anything else is assumed to keep its name under the parent.
    private static DepotEntry? ToFolder(P4Record record, P4Context ctx, string clientDirPath, ClientViewMapper? mapper)
    {
        var depotDir = record.Require("dir");
        var name = P4Path.Unescape(P4Path.FileName(depotDir));
        var clientPath = mapper?.DepotToClientDir(depotDir)
                         ?? (ctx.Client is { } client && depotDir.StartsWith($"//{client}/", StringComparison.Ordinal)
                             ? depotDir
                             : P4Path.Combine(clientDirPath, P4Path.FileName(depotDir)));
        return clientPath is null ? null : new DepotEntry(DepotEntryKind.Folder, name, clientPath, null) { DepotPath = depotDir };
    }

    private static FileState ToState(P4Record record, P4Context ctx, string clientDirPath, string? clientRoot)
    {
        var state = RecordMappers.ToFileState(record, ctx.Client ?? "", clientRoot ?? "");
        // Without a root the mapper cannot rebuild the //client path; the folder is still known.
        return state.ClientPath is null
            ? state with { ClientPath = P4Path.Combine(clientDirPath, P4Path.FileName(state.DepotPath)) }
            : state;
    }

    private static bool IsHiddenAtHead(FileState state) =>
        !state.IsOpened && state.HeadAction is "delete" or "move/delete";

    private static void Sort(List<DepotEntry> entries) =>
        entries.Sort(static (left, right) =>
        {
            if (left.Kind != right.Kind)
            {
                return left.Kind == DepotEntryKind.Folder ? -1 : 1;
            }

            var byName = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Name, right.Name);
        });

    private static string EntriesKey(P4Context ctx, string clientDirPath) => $"dirs:{ctx.Client ?? "-"}:{clientDirPath}";

    private static string StatesKey(P4Context ctx, string clientDirPath) => $"fstat:{ctx.Client ?? "-"}:{clientDirPath}";
}
