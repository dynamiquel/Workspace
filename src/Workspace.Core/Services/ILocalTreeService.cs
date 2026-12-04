using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>One workspace folder: local entries merged with fstat, mapped through the client view.</summary>
public interface ILocalTreeService
{
    /// <param name="showLocalOnly">Include files on disk that the depot does not know.</param>
    Task<IReadOnlyList<DepotEntry>> ListChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, bool showLocalOnly, CancellationToken ct);

    /// <summary>The last fstat for this folder, so the tree can show it before the local scan finishes.</summary>
    Task<IReadOnlyList<FileState>?> GetCachedFstatAsync(P4Context ctx, string clientDirPath, CancellationToken ct);
}
