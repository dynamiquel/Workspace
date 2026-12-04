using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>
/// Pending and submitted changelists. Pending data is always revalidated; submitted descriptions are
/// immutable and cached forever.
/// </summary>
public sealed class ChangelistService(
    IP4Runner runner,
    IChangeNotifier notifier,
    ICacheStore cache,
    TimeProvider time,
    ILogger<ChangelistService> logger) : IChangelistService
{
    public async Task<IReadOnlyList<PendingChangelist>> GetPendingAsync(
        P4Context ctx, bool allMyClients, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);

        // One changes query and one fstat query; both are bounded and run together.
        var changesTask = runner.RunAsync(
            ctx, allMyClients ? P4Commands.PendingChangesForUser(ctx.User) : P4Commands.PendingChanges(client), ct);
        var filesTask = runner.RunAsync(ctx, P4Commands.OpenedFiles(client), ct);
        await Task.WhenAll(changesTask, filesTask).ConfigureAwait(false);

        var changes = (await changesTask.ConfigureAwait(false)).Records
            .Select(RecordMappers.ToChangelistSummary)
            .OrderByDescending(change => change.Number)
            .ToList();
        var opened = (await filesTask.ConfigureAwait(false)).Records
            .Where(record => record.Has("depotFile"))
            .Select(record => RecordMappers.ToFileState(record, client, ""))
            .ToList();

        var shelved = await LoadShelvedAsync(ctx, changes.Where(change => change.HasShelvedFiles).Select(change => change.Number), ct)
            .ConfigureAwait(false);
        var pending = GroupPending(ctx, changes, opened, shelved, time.GetUtcNow());
        await cache.TrySetAsync(PendingKey(ctx, allMyClients), pending, logger, ct).ConfigureAwait(false);
        return pending;
    }

    public async Task<IReadOnlyList<ChangelistSummary>> GetPendingSummariesAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.PendingChanges(client), ct).ConfigureAwait(false);
        var changes = result.Records.Select(RecordMappers.ToChangelistSummary)
                                    .OrderByDescending(change => change.Number)
                                    .ToList();
        // The default changelist has no 'changes' record, but it is always a valid target.
        changes.Insert(0, new ChangelistSummary(0, ctx.User, client, time.GetUtcNow(), "", ChangelistStatus.Pending, false));
        return changes;
    }

    public Task<IReadOnlyList<PendingChangelist>?> GetCachedPendingAsync(
        P4Context ctx, bool allMyClients, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return cache.TryGetAsync<IReadOnlyList<PendingChangelist>>(PendingKey(ctx, allMyClients), logger, ct);
    }

    public async Task<ChangelistFiles> GetPendingFilesAsync(P4Context ctx, int change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);

        ChangelistSummary summary;
        IReadOnlyList<ShelvedFile> shelved;
        IReadOnlyList<P4Record> openedRecords;
        if (change == 0)
        {
            // describe does not accept the default changelist; it has no shelf.
            summary = new ChangelistSummary(0, ctx.User, client, time.GetUtcNow(), "", ChangelistStatus.Pending, false);
            shelved = [];
            var result = await runner.RunAsync(ctx, P4Commands.OpenedFiles(client), ct).ConfigureAwait(false);
            openedRecords = [.. result.Records];
        }
        else
        {
            var describeTask = runner.RunAsync(ctx, P4Commands.DescribeShelved([change]), ct);
            var filesTask = runner.RunAsync(ctx, P4Commands.OpenedFilesInChange(client, change), ct);
            await Task.WhenAll(describeTask, filesTask).ConfigureAwait(false);

            var describe = await describeTask.ConfigureAwait(false);
            var record = describe.Records.FirstOrDefault(record =>
                record.Get("change") is { } value && RecordMappers.ParseChange(value) == change);
            record ??= describe.Records.FirstOrDefault();
            summary = record is null
                ? new ChangelistSummary(change, ctx.User, client, time.GetUtcNow(), "", ChangelistStatus.Pending, false)
                : RecordMappers.ToChangelistSummary(record);
            shelved = record is null ? [] : RecordMappers.ToShelvedFiles(record);
            openedRecords = [.. (await filesTask.ConfigureAwait(false)).Records];
        }

        var opened = openedRecords
            // fstat -e also emits a description-only record; it is not a file.
            .Where(record => record.Has("depotFile"))
            .Select(record => RecordMappers.ToFileState(record, client, ""))
            .Where(state => state.OpenChange == change)
            .ToList();
        if (shelved.Count > 0 && !summary.HasShelvedFiles)
        {
            summary = summary with { HasShelvedFiles = true };
        }

        return new ChangelistFiles(summary, opened, shelved);
    }

    public async Task<IReadOnlyList<ChangelistSummary>> GetSubmittedAsync(
        P4Context ctx, string? user, int? beforeChange, int max, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        var client = RequireClient(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.SubmittedChanges(client, user, beforeChange, max), ct)
            .ConfigureAwait(false);
        return [.. result.Records.Select(RecordMappers.ToChangelistSummary).OrderByDescending(change => change.Number)];
    }

    public async Task<SubmittedChangelist> DescribeSubmittedAsync(P4Context ctx, int change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        var key = DescribeKey(change);
        if (await cache.TryGetAsync<SubmittedChangelist>(key, logger, ct).ConfigureAwait(false) is { } cached)
        {
            return cached;
        }

        var result = await runner.RunAsync(ctx, P4Commands.DescribeSubmitted(change), ct).ConfigureAwait(false);
        var record = result.Records.FirstOrDefault()
            ?? throw new P4Exception(P4ErrorKind.ParseError, $"'p4 describe {change}' returned no record.");
        var submitted = RecordMappers.ToSubmittedChangelist(record);
        // Submitted changelists never change; a cache failure only costs a query next time.
        await cache.TrySetAsync(key, submitted, logger, ct).ConfigureAwait(false);
        return submitted;
    }

    public async Task<int> CreateAsync(P4Context ctx, string description, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);
        var spec = ChangeSpec.NewSpec(client, ctx.User, description).ToText();
        var result = await runner.RunAsync(ctx, P4Commands.ChangeSpecIn(spec), ct).ConfigureAwait(false);
        var change = RecordMappers.ToCreatedChange(result.RawText);
        PublishPending();
        return change;
    }

    public async Task SetDescriptionAsync(P4Context ctx, int change, string description, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegative(change);
        var result = await runner.RunAsync(ctx, P4Commands.ChangeSpecOut(change), ct).ConfigureAwait(false);
        var spec = ChangeSpec.Parse(result.RawText).WithDescription(description);
        await runner.RunAsync(ctx, P4Commands.ChangeSpecIn(spec.ToText()), ct).ConfigureAwait(false);
        PublishPending();
    }

    public async Task DeleteAsync(P4Context ctx, int change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        await runner.RunAsync(ctx, P4Commands.DeleteChange(change), ct).ConfigureAwait(false);
        PublishPending();
    }

    /// <summary>
    /// Pre-checks the same failures the server would report, so the UI can offer a useful next step. A shelf throws
    /// <see cref="ShelvedFilesExistException"/>; unresolved files throw a <see cref="P4Exception"/> listing them.
    /// </summary>
    public async Task SubmitAsync(P4Context ctx, int change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        var files = await GetPendingFilesAsync(ctx, change, ct).ConfigureAwait(false);
        var unresolved = files.Opened.Where(file => file.NeedsResolve).Select(file => file.DepotPath).ToList();
        if (unresolved.Count > 0)
        {
            throw new P4Exception(P4ErrorKind.Generic,
                                  "These files still need resolve:\n" + string.Join('\n', unresolved),
                                  P4Commands.Submit(change));
        }

        if (files.Shelved.Count > 0 || files.Summary.HasShelvedFiles)
        {
            throw new ShelvedFilesExistException(change);
        }

        await runner.RunAsync(ctx, P4Commands.Submit(change), ct).ConfigureAwait(false);
        PublishPending();
        notifier.Publish(new ChangeScope.Have());
        notifier.Publish(new ChangeScope.Submitted());
    }

    public async Task RevertAsync(
        P4Context ctx, int change, IReadOnlyList<string>? depotPaths, bool unchangedOnly, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegative(change);
        var paths = depotPaths is { Count: > 0 } ? depotPaths : [$"//{RequireClient(ctx)}/..."];
        await runner.RunAsync(ctx, P4Commands.Revert(change, paths, unchangedOnly), ct).ConfigureAwait(false);
        PublishPending();
        if (depotPaths is { Count: > 0 })
        {
            notifier.Publish(new ChangeScope.Files(depotPaths));
        }
    }

    public async Task ShelveAsync(
        P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        var command = depotPaths is { Count: > 0 }
            ? P4Commands.ShelveFiles(change, depotPaths)
            : P4Commands.ShelveReplaceAll(change);
        await runner.RunAsync(ctx, command, ct).ConfigureAwait(false);
        PublishPending();
    }

    public async Task DeleteShelfAsync(
        P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        await runner.RunAsync(ctx, P4Commands.DeleteShelf(change, depotPaths), ct).ConfigureAwait(false);
        PublishPending();
    }

    public async Task UnshelveAsync(
        P4Context ctx, int fromChange, int intoChange, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fromChange);
        ArgumentOutOfRangeException.ThrowIfNegative(intoChange);
        await runner.RunAsync(ctx, P4Commands.Unshelve(fromChange, intoChange, depotPaths), ct).ConfigureAwait(false);
        PublishPending();
        if (depotPaths is { Count: > 0 })
        {
            notifier.Publish(new ChangeScope.Files(depotPaths));
        }
    }

    public async Task ReopenAsync(
        P4Context ctx, int intoChange, IReadOnlyList<string> depotPaths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(depotPaths);
        ArgumentOutOfRangeException.ThrowIfNegative(intoChange);
        if (depotPaths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(depotPaths));
        }

        await runner.RunAsync(ctx, P4Commands.Reopen(intoChange, depotPaths), ct).ConfigureAwait(false);
        PublishPending();
        notifier.Publish(new ChangeScope.Files(depotPaths));
    }

    /// <summary>
    /// Groups one fstat result by change. Files opened in another client's pending CL cannot be seen by this
    /// client's fstat, so only the shelf count is known for those (<paramref name="allMyClients"/>).
    /// </summary>
    internal static IReadOnlyList<PendingChangelist> GroupPending(
        P4Context ctx,
        IReadOnlyList<ChangelistSummary> changes,
        IReadOnlyList<FileState> opened,
        IReadOnlyDictionary<int, IReadOnlyList<ShelvedFile>> shelved,
        DateTimeOffset now)
    {
        var openedByChange = opened
            .Where(file => file.OpenChange is not null)
            .GroupBy(file => file.OpenChange!.Value)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<FileState>)[.. group]);

        var result = new List<PendingChangelist>(changes.Count + 1);
        foreach (var change in changes.OrderByDescending(change => change.Number))
        {
            var files = openedByChange.GetValueOrDefault(change.Number, []);
            var shelves = shelved.GetValueOrDefault(change.Number, []);
            var hasShelf = change.HasShelvedFiles || shelves.Count > 0;
            var summary = change with { HasShelvedFiles = hasShelf };
            result.Add(ToPending(summary, files, shelves.Count));
        }

        if (openedByChange.TryGetValue(0, out var @default))
        {
            var summary = new ChangelistSummary(0, ctx.User, ctx.Client ?? "", now, "", ChangelistStatus.Pending, false);
            result.Insert(0, ToPending(summary, @default, 0));
        }

        // This client's fstat cannot see files opened in another client; their cards show the shelf count only.
        return result;
    }

    private static PendingChangelist ToPending(
        ChangelistSummary summary, IReadOnlyList<FileState> opened, int shelvedCount) => new(
        summary,
        OpenedCount: opened.Count,
        ShelvedCount: shelvedCount,
        AnyNeedsResolve: opened.Any(file => file.NeedsResolve),
        AnyOutdated: opened.Any(file => file.IsOutdated));

    private async Task<IReadOnlyDictionary<int, IReadOnlyList<ShelvedFile>>> LoadShelvedAsync(
        P4Context ctx, IEnumerable<int> changes, CancellationToken ct)
    {
        var numbers = changes.Distinct().ToList();
        if (numbers.Count == 0)
        {
            return new Dictionary<int, IReadOnlyList<ShelvedFile>>();
        }

        var result = await runner.RunAsync(ctx, P4Commands.DescribeShelved(numbers), ct).ConfigureAwait(false);
        var map = new Dictionary<int, IReadOnlyList<ShelvedFile>>();
        foreach (var record in result.Records)
        {
            if (record.Get("change") is not { } value)
            {
                continue;
            }

            var files = RecordMappers.ToShelvedFiles(record);
            if (files.Count > 0)
            {
                map[RecordMappers.ParseChange(value)] = files;
            }
        }

        return map;
    }

    private static string RequireClient(P4Context ctx) =>
        ctx.Client ?? throw new InvalidOperationException("Reading changelists needs a workspace.");

    private static string PendingKey(P4Context ctx, bool allMyClients) =>
        $"pending:{ctx.Client ?? "-"}:{(allMyClients ? "all" : "workspace")}";

    private static string DescribeKey(int change) => $"describe:-:{change}";

    private void PublishPending() => notifier.Publish(new ChangeScope.Pending());
}
