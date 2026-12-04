using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IChangelistService
{
    Task<IReadOnlyList<PendingChangelist>> GetPendingAsync(P4Context ctx, bool allMyClients, CancellationToken ct);

    /// <summary>The default changelist (number 0), then this workspace's numbered ones, newest first. One query; for pickers.</summary>
    Task<IReadOnlyList<ChangelistSummary>> GetPendingSummariesAsync(P4Context ctx, CancellationToken ct);

    Task<ChangelistFiles> GetPendingFilesAsync(P4Context ctx, int change, CancellationToken ct);
    Task<IReadOnlyList<ChangelistSummary>> GetSubmittedAsync(P4Context ctx, string? user, int? beforeChange, int max, CancellationToken ct);
    Task<SubmittedChangelist> DescribeSubmittedAsync(P4Context ctx, int change, CancellationToken ct);
    Task<int> CreateAsync(P4Context ctx, string description, CancellationToken ct);
    Task SetDescriptionAsync(P4Context ctx, int change, string description, CancellationToken ct);
    Task DeleteAsync(P4Context ctx, int change, CancellationToken ct);
    Task SubmitAsync(P4Context ctx, int change, CancellationToken ct);
    Task RevertAsync(P4Context ctx, int change, IReadOnlyList<string>? depotPaths, bool unchangedOnly, CancellationToken ct);

    /// <param name="depotPaths">Null replaces the whole shelf (-r).</param>
    Task ShelveAsync(P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct);
    Task DeleteShelfAsync(P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct);
    Task UnshelveAsync(P4Context ctx, int fromChange, int intoChange, IReadOnlyList<string>? depotPaths, CancellationToken ct);
    Task ReopenAsync(P4Context ctx, int intoChange, IReadOnlyList<string> depotPaths, CancellationToken ct);

    /// <summary>The last pending list, for cache-first display. Never runs p4.</summary>
    Task<IReadOnlyList<PendingChangelist>?> GetCachedPendingAsync(P4Context ctx, bool allMyClients, CancellationToken ct);
}
