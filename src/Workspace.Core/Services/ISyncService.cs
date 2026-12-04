using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface ISyncService
{
    Task<int> GetHeadChangeAsync(P4Context ctx, CancellationToken ct);
    Task<SyncRecord> SyncWorkspaceAsync(P4Context ctx, int change, IProgress<SyncProgress> progress, CancellationToken ct);

    /// <summary>
    /// Runs a force sync for the writable files reported by <see cref="WritableFilesException"/>, then records the
    /// full sync and publishes the scopes. Call it only after the rest of the workspace sync completed.
    /// </summary>
    Task<SyncRecord> ForceSyncWritableFilesAsync(
        P4Context ctx, int change, IReadOnlyList<string> localPaths, IProgress<SyncProgress> progress, CancellationToken ct);

    Task<SyncRecord?> GetLastFullSyncAsync(string client, CancellationToken ct);
    Task<int?> GetApproxHaveChangeAsync(P4Context ctx, CancellationToken ct);
}
