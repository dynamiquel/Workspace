using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IFileStatusService
{
    Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct);
    Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct);
    Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct);

    // The overloads with a root and view translate imported depot folders and local paths.
    Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, CancellationToken ct);
    Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, string clientRoot, CancellationToken ct);
    Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, string clientRoot, CancellationToken ct);

    /// <summary>The last <see cref="ListDepotChildrenAsync"/> result for this folder, or null.</summary>
    Task<IReadOnlyList<DepotEntry>?> GetCachedDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct);

    /// <summary>The last <see cref="FstatDirAsync"/> result for this folder, or null.</summary>
    Task<IReadOnlyList<FileState>?> GetCachedFstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct);
}
