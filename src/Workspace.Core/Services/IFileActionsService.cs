using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IFileActionsService
{
    Task EditAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct);
    Task AddAsync(P4Context ctx, int change, IReadOnlyList<string> localPaths, CancellationToken ct);
    Task DeleteAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct);
    Task MoveAsync(P4Context ctx, int change, string fromPath, string toPath, CancellationToken ct);
    Task SyncPathsAsync(P4Context ctx, IReadOnlyList<string> fileSpecs, IProgress<SyncProgress>? progress, CancellationToken ct);

    /// <summary>Revert opened files wherever they are opened.</summary>
    Task RevertAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct);
}
