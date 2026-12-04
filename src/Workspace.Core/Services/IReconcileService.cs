using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>Reconcile offline work: a preview the user can trim, then the selected entries.</summary>
public interface IReconcileService
{
    Task<IReadOnlyList<ReconcileEntry>> PreviewAsync(
        P4Context ctx, int change, string clientDirPath, string clientRoot, CancellationToken ct);

    Task ReconcileAsync(P4Context ctx, int change, IReadOnlyList<ReconcileEntry> entries, CancellationToken ct);
}
