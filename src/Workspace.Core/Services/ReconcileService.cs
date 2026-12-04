using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>Runs <c>reconcile -n</c> for the preview and only the checked files for the write.</summary>
public sealed class ReconcileService(IP4Runner runner, IChangeNotifier notifier) : IReconcileService
{
    public async Task<IReadOnlyList<ReconcileEntry>> PreviewAsync(
        P4Context ctx, int change, string clientDirPath, string clientRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var command = P4Commands.Reconcile(change, clientDirPath, preview: true);
        var result = await runner.RunAsync(ctx, command, ct).ConfigureAwait(false);
        return [.. result.Records.Select(record => RecordMappers.ToReconcileEntry(record, ctx.Client ?? "", clientRoot))];
    }

    public async Task ReconcileAsync(
        P4Context ctx, int change, IReadOnlyList<ReconcileEntry> entries, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (entries.Count == 0)
        {
            return;
        }

        // The preview may list a local file; reconcile resolves that through the client view.
        var paths = entries.Select(entry => entry.ClientPath ?? entry.DepotPath).ToList();
        await runner.RunAsync(ctx, P4Commands.ReconcileFiles(change, paths), ct).ConfigureAwait(false);
        notifier.Publish(new ChangeScope.Files([.. entries.Select(entry => entry.DepotPath)]));
        notifier.Publish(new ChangeScope.Pending());
    }
}
