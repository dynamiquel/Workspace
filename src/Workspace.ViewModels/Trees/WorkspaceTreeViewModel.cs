using Workspace.Core.Services;

namespace Workspace.ViewModels.Trees;

/// <summary>
/// The workspace view: one local folder at a time, filtered by the client view, merged with fstat.
/// "Show local-only files" adds disk files the depot does not know. Never recurses; UI-thread only except loads.
/// </summary>
public sealed class WorkspaceTreeViewModel(ILocalTreeService local) : ExplorerTreeViewModel
{
    public bool ShowLocalOnly { get; private set; }

    public void SetShowLocalOnly(bool showLocalOnly) => ShowLocalOnly = showLocalOnly;

    /// <summary>Loads the client root's children; call on the UI thread after a connect.</summary>
    public override async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadRootNodesAsync(CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || ctx.Client is not { } client)
        {
            return [];
        }

        var entries = await local.ListChildrenAsync(ctx, $"//{client}", root, mapper, ShowLocalOnly, ct).ConfigureAwait(false);
        return ToNodes(entries, mapper, root);
    }

    protected override async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(
        ExplorerNodeViewModel node, CancellationToken ct)
    {
        if (Context is not { } ctx || ClientRoot is not { } root || Mapper is not { } mapper || !node.IsFolder)
        {
            return [];
        }

        var entries = await local.ListChildrenAsync(ctx, node.ClientPath, root, mapper, ShowLocalOnly, ct).ConfigureAwait(false);
        return ToNodes(entries, mapper, root);
    }
}
