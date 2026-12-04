using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeSyncService : ISyncService
{
    public int HeadChange { get; set; } = 100;

    public int? ApproxHave { get; set; } = 90;

    public SyncRecord? LastFull { get; set; }

    public int ProgressReports { get; set; }

    public List<int> SyncedChanges { get; } = [];

    /// <summary>When non-empty, the first sync throws <see cref="WritableFilesException"/> with these paths.</summary>
    public IReadOnlyList<string> WritableOnFirstSync { get; set; } = [];

    public List<string> ForcedWritablePaths { get; } = [];

    private bool _writableThrown;

    public Task<int> GetHeadChangeAsync(P4Context ctx, CancellationToken ct) => Task.FromResult(HeadChange);

    public Task<SyncRecord> SyncWorkspaceAsync(
        P4Context ctx, int change, IProgress<SyncProgress> progress, CancellationToken ct)
    {
        if (!_writableThrown && WritableOnFirstSync.Count > 0)
        {
            _writableThrown = true;
            throw new WritableFilesException(WritableOnFirstSync);
        }

        return Complete(ctx, change, progress);
    }

    public Task<SyncRecord> ForceSyncWritableFilesAsync(
        P4Context ctx, int change, IReadOnlyList<string> localPaths, IProgress<SyncProgress> progress,
        CancellationToken ct)
    {
        ForcedWritablePaths.AddRange(localPaths);
        progress.Report(new SyncProgress(1, localPaths.Count, 1, null, localPaths[0]));
        return Complete(ctx, change, progress);
    }

    private Task<SyncRecord> Complete(P4Context ctx, int change, IProgress<SyncProgress> progress)
    {
        SyncedChanges.Add(change);
        progress.Report(new SyncProgress(5, 10, 50, 100, "//demo/Dev/a.cpp"));
        ProgressReports++;
        var record = new SyncRecord(ctx.Client ?? "-", change, DateTimeOffset.UnixEpoch);
        LastFull = record;
        return Task.FromResult(record);
    }

    public Task<SyncRecord?> GetLastFullSyncAsync(string client, CancellationToken ct) => Task.FromResult(LastFull);

    public Task<int?> GetApproxHaveChangeAsync(P4Context ctx, CancellationToken ct) => Task.FromResult(ApproxHave);
}
