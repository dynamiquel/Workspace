using Microsoft.Extensions.Options;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Models;
using Workspace.Core.Settings;

namespace Workspace.Core.Services;

/// <summary>
/// Full-workspace sync. Only <see cref="SyncWorkspaceAsync"/> and the writable-file retry record a
/// last-synced entry; path syncs go through <see cref="IFileActionsService"/> and never touch it.
/// </summary>
public sealed class SyncService(
    IP4Runner runner,
    SyncHistoryStore history,
    IChangeNotifier notifier,
    IOptionsMonitor<P4Options> options,
    TimeProvider time) : ISyncService
{
    private const string ClobberPrefix = "Can't clobber writable file ";

    public async Task<int> GetHeadChangeAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.HeadChange(client), ct).ConfigureAwait(false);
        return FirstChange(result) ?? 0;
    }

    public async Task<SyncRecord> SyncWorkspaceAsync(
        P4Context ctx, int change, IProgress<SyncProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        ArgumentNullException.ThrowIfNull(progress);
        var client = RequireClient(ctx);

        var command = P4Commands.SyncWorkspace(client, change, options.CurrentValue.SyncParallelThreads);
        var errors = await StreamSyncAsync(ctx, command, progress, ct, null, null).ConfigureAwait(false);

        // P4V asks before replacing writable files; so do we. This must not be reported as a generic sync error.
        var writable = FindWritableFiles(errors);
        if (writable.Count > 0)
        {
            throw new WritableFilesException(writable);
        }

        ThrowIfErrors(errors, command);
        return await CompleteAsync(ctx, client, change, ct).ConfigureAwait(false);
    }

    public async Task<SyncRecord> ForceSyncWritableFilesAsync(
        P4Context ctx, int change, IReadOnlyList<string> localPaths, IProgress<SyncProgress> progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        ArgumentNullException.ThrowIfNull(localPaths);
        ArgumentNullException.ThrowIfNull(progress);
        var client = RequireClient(ctx);
        if (localPaths.Count == 0)
        {
            throw new ArgumentException("At least one writable path is required.", nameof(localPaths));
        }

        // sync accepts local paths; escaping keeps a literal @ # % * from being read as a wildcard.
        var escaped = localPaths.Select(P4Path.EscapeForArg).ToList();
        var command = P4Commands.SyncPaths(escaped, force: true) with { Priority = P4Priority.Background };
        progress.Report(new SyncProgress(0, localPaths.Count, 0, null, "Force syncing writable files..."));
        var errors = await StreamSyncAsync(ctx, command, progress, ct, localPaths.Count, null).ConfigureAwait(false);
        ThrowIfErrors(errors, command);
        return await CompleteAsync(ctx, client, change, ct).ConfigureAwait(false);
    }

    public Task<SyncRecord?> GetLastFullSyncAsync(string client, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(client);
        return history.GetLatestAsync(client, ct);
    }

    public async Task<int?> GetApproxHaveChangeAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = RequireClient(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.ApproxHaveChange(client), ct).ConfigureAwait(false);
        return FirstChange(result);
    }

    private async Task<List<P4Message>> StreamSyncAsync(
        P4Context ctx, P4Command command, IProgress<SyncProgress> progress, CancellationToken ct,
        long? filesTotal, long? bytesTotal)
    {
        long filesDone = 0;
        long bytesDone = 0;
        string? currentFile = null;
        var errors = new List<P4Message>();

        await foreach (var output in runner.StreamAsync(ctx, command, ct).ConfigureAwait(false))
        {
            switch (output)
            {
                case P4RecordOutput { Record: var fileRecord } when fileRecord.Has("depotFile"):
                    filesDone++;
                    bytesDone += fileRecord.GetLong("fileSize") ?? 0;
                    filesTotal ??= fileRecord.GetLong("totalFileCount");
                    bytesTotal ??= fileRecord.GetLong("totalFileSize");
                    currentFile = fileRecord.Get("depotFile");
                    progress.Report(new SyncProgress(filesDone, filesTotal, bytesDone, bytesTotal, currentFile));
                    break;
                case P4MessageOutput { Message.Severity: >= P4Severity.Failed } failed:
                    errors.Add(failed.Message);
                    break;
            }
        }

        return errors;
    }

    private async Task<SyncRecord> CompleteAsync(P4Context ctx, string client, int change, CancellationToken ct)
    {
        // A cancelled sync must not be recorded as the last full sync; the stream throws before this point.
        var record = new SyncRecord(client, change, time.GetUtcNow());
        await history.AddAsync(record, ct).ConfigureAwait(false);
        notifier.Publish(new ChangeScope.Have());
        // A sync can schedule resolves, so the pending list may have changed too.
        notifier.Publish(new ChangeScope.Pending());
        return record;
    }

    private static List<string> FindWritableFiles(IReadOnlyList<P4Message> errors) =>
        [.. errors.Select(error => error.Text.TrimStart())
                  .Where(text => text.StartsWith(ClobberPrefix, StringComparison.OrdinalIgnoreCase))
                  .Select(text => text[ClobberPrefix.Length..].Trim())
                  .Where(path => path.Length > 0)
                  .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static void ThrowIfErrors(IReadOnlyList<P4Message> errors, P4Command command)
    {
        if (errors.Count > 0)
        {
            throw new P4Exception(P4ErrorKind.Generic, string.Join('\n', errors.Select(error => error.Text)), command);
        }
    }

    private static int? FirstChange(P4Result result) =>
        result.Records.Count == 0 ? null : RecordMappers.ParseChange(result.Records[0].Require("change"));

    private static string RequireClient(P4Context ctx) =>
        ctx.Client ?? throw new InvalidOperationException("Syncing needs a workspace.");
}
