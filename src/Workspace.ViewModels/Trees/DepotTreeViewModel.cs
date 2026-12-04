using Workspace.Core.Services;

namespace Workspace.ViewModels.Trees;

/// <summary>
/// The depot view: the current workspace's mapped folders, one level per expand, cache-first.
/// Only the client view is queried, so other depots never appear. UI-thread only except the load callbacks.
/// </summary>
public sealed class DepotTreeViewModel(IFileStatusService status) : ExplorerTreeViewModel
{
    /// <summary>Loads the top-level mapped folders; runs off the UI thread.</summary>
    public override async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadRootNodesAsync(CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || ctx.Client is not { } client)
        {
            return [];
        }

        var entries = await status.ListDepotChildrenAsync(ctx, $"//{client}", root, mapper, ct).ConfigureAwait(false);
        return ToNodes(entries, mapper, root);
    }

    /// <summary>The last root listing, shown before the fresh one on a cold start or a reconnect.</summary>
    public async Task<IReadOnlyList<ExplorerNodeViewModel>?> LoadCachedRootNodesAsync(CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || ctx.Client is not { } client)
        {
            return null;
        }

        var entries = await status.GetCachedDepotChildrenAsync(ctx, $"//{client}", ct).ConfigureAwait(false);
        return entries is null ? null : ToNodes(entries, mapper, root);
    }

    protected override async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(
        ExplorerNodeViewModel node, CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || !node.IsFolder)
        {
            return [];
        }

        var entries = await status.ListDepotChildrenAsync(ctx, node.ClientPath, root, mapper, ct).ConfigureAwait(false);
        return ToNodes(entries, mapper, root);
    }

    protected override async Task<IReadOnlyList<ExplorerNodeViewModel>?> LoadCachedChildrenAsync(
        ExplorerNodeViewModel node, CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || !node.IsFolder)
        {
            return null;
        }

        var entries = await status.GetCachedDepotChildrenAsync(ctx, node.ClientPath, ct).ConfigureAwait(false);
        return entries is null ? null : ToNodes(entries, mapper, root);
    }
}
