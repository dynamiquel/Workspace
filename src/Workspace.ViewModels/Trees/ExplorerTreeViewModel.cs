using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.ViewModels.Collections;
using Workspace.ViewModels.Menus;

namespace Workspace.ViewModels.Trees;

/// <summary>Common plumbing for the depot and workspace trees: the flattened tree plus reveal and context menus.</summary>
public abstract class ExplorerTreeViewModel : ViewModelBase
{
    protected ExplorerTreeViewModel()
    {
        Tree = new FlatTreeViewModel<ExplorerNodeViewModel>(
            LoadChildrenAsync, node => node.IsFolder, ExplorerNodeViewModel.Identity, LoadCachedChildrenAsync);
    }

    public FlatTreeViewModel<ExplorerNodeViewModel> Tree { get; }

    protected P4Context? Context { get; private set; }

    protected string? ClientRoot { get; private set; }

    protected ClientViewMapper? Mapper { get; private set; }

    /// <summary>True once a connection with a client and view has been handed to the tree.</summary>
    public bool IsConfigured => Context is { Client: not null } && ClientRoot is not null && Mapper is not null;

    public void SetWorkspace(P4Context? context, string? clientRoot, ClientViewMapper? mapper)
    {
        Context = context;
        ClientRoot = clientRoot;
        Mapper = mapper;
    }

    public RangeObservableCollection<FlatTreeRow> Rows => Tree.Rows;

    public FlatTreeRow? SelectedRow
    {
        get => Tree.SelectedRow;
        set => Tree.SelectedRow = value;
    }

    /// <summary>Right-click menus are built by the explorer; null leaves the tree without one.</summary>
    public Func<FlatTreeRow, IReadOnlyList<MenuItemViewModel>>? ContextMenuBuilder
    {
        get => Tree.ContextMenuBuilder;
        set => Tree.ContextMenuBuilder = value;
    }

    public event EventHandler<FlatTreeActivatedEventArgs<ExplorerNodeViewModel>>? Activated
    {
        add => Tree.Activated += value;
        remove => Tree.Activated -= value;
    }

    public event EventHandler<FlatTreeRow>? ScrollIntoViewRequested
    {
        add => Tree.ScrollIntoViewRequested += value;
        remove => Tree.ScrollIntoViewRequested -= value;
    }

    public void Clear() => Tree.Clear();

    /// <summary>Reloads the children of the selected row, or its parent when it is collapsed (F5).</summary>
    public Task RefreshSelectedAsync() => Tree.RefreshSelectedAsync();

    /// <summary>Reloads the expanded folders that contain the given depot paths.</summary>
    public async Task RefreshPathsAsync(IReadOnlyList<string> depotPaths, CancellationToken ct)
    {
        if (Context is null || ClientRoot is null || Mapper is not { } mapper)
        {
            return;
        }

        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var depotPath in depotPaths)
        {
            if (mapper.DepotToClientDir(P4Path.Parent(depotPath)) is { } folder)
            {
                folders.Add(folder);
            }
        }

        foreach (var folder in folders)
        {
            var row = Tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>()
                          .LastOrDefault(r => r.IsExpanded && r.Node.IsFolder
                                              && string.Equals(r.Node.ClientPath, folder, StringComparison.OrdinalIgnoreCase));
            if (row is not null)
            {
                await Tree.RefreshAsync(row);
            }
        }
    }

    /// <summary>Expands each level to <paramref name="clientPath"/> and selects it.</summary>
    public Task<bool> RevealPathAsync(string clientPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientPath);
        var path = PathFromRoot(clientPath);
        return path.Count == 0 ? Task.FromResult(false) : Tree.RevealAsync(path);
    }

    /// <summary>Expands each level: <c>//client/a/b</c> to <c>[//client/a, //client/a/b]</c>.</summary>
    public static IReadOnlyList<ExplorerNodeViewModel> PathFromRoot(string clientPath)
    {
        var parts = clientPath.TrimEnd('/').Split('/');
        if (parts.Length < 4)
        {
            return [];
        }

        var path = new List<ExplorerNodeViewModel>(parts.Length - 3);
        for (var i = 3; i < parts.Length; i++)
        {
            var nodePath = string.Join('/', parts[..(i + 1)]);
            path.Add(Placeholder(nodePath));
        }

        return path;
    }

    /// <summary>Reloads every visible expanded folder in place (e.g. after the local-only toggle changes).</summary>
    public async Task RefreshExpandedAsync()
    {
        foreach (var row in Tree.Rows.OfType<FlatTreeRow<ExplorerNodeViewModel>>().ToList())
        {
            if (row.IsExpanded && row.HasChildren)
            {
                await Tree.RefreshAsync(row);
            }
        }
    }

    protected abstract Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(
        ExplorerNodeViewModel node, CancellationToken ct);

    /// <summary>Loads the top-level rows; runs off the UI thread, so the caller applies them with SetRoots.</summary>
    public abstract Task<IReadOnlyList<ExplorerNodeViewModel>> LoadRootNodesAsync(CancellationToken ct);

    public void SetRoots(IReadOnlyList<ExplorerNodeViewModel> roots) => Tree.SetRoots(roots);

    protected virtual Task<IReadOnlyList<ExplorerNodeViewModel>?> LoadCachedChildrenAsync(
        ExplorerNodeViewModel node, CancellationToken ct) => Task.FromResult<IReadOnlyList<ExplorerNodeViewModel>?>(null);

    protected static List<ExplorerNodeViewModel> ToNodes(
        IReadOnlyList<DepotEntry> entries, ClientViewMapper mapper, string clientRoot) =>
        [.. entries.Select(entry => new ExplorerNodeViewModel(
            entry, entry.State?.LocalPath ?? mapper.ClientToLocal(entry.ClientPath, clientRoot)))];

    // Reveal compares nodes by client path; the name is only used if the row has to be created before loading.
    private static ExplorerNodeViewModel Placeholder(string clientPath) =>
        new(new DepotEntry(DepotEntryKind.Folder, P4Path.FileName(clientPath), clientPath, null), null);
}
