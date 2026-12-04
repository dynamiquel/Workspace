using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IHistoryService
{
    Task<IReadOnlyList<FileRevision>> GetFileHistoryAsync(P4Context ctx, string path, int? beforeRev, int max, CancellationToken ct);
    Task<IReadOnlyList<ChangelistSummary>> GetFolderHistoryAsync(P4Context ctx, string clientDirPath, int? beforeChange, int max, CancellationToken ct);
}
