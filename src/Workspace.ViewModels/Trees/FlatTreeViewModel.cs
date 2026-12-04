using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.ViewModels.Collections;
using Workspace.ViewModels.Menus;

namespace Workspace.ViewModels.Trees;

/// <summary>
/// A lazy tree flattened into one virtualized list. This base is what the view binds to: rows, selection
/// and the keyboard and mouse actions. UI-thread only.
/// </summary>
public abstract partial class FlatTreeViewModel : ViewModelBase
{
    /// <summary>The visible rows in display order; every change is one batch.</summary>
    public RangeObservableCollection<FlatTreeRow> Rows { get; } = [];

    [ObservableProperty]
    public partial FlatTreeRow? SelectedRow { get; set; }

    /// <summary>The view scrolls the row into view (after a reveal).</summary>
    public event EventHandler<FlatTreeRow>? ScrollIntoViewRequested;

    /// <summary>Builds the right-click menu for a row; null or empty means no menu. Set by the owning panel.</summary>
    public Func<FlatTreeRow, IReadOnlyList<MenuItemViewModel>>? ContextMenuBuilder { get; set; }

    /// <summary>Chevron click.</summary>
    public Task ToggleAsync(FlatTreeNodeRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsExpanded)
        {
            CollapseRow(row);
            return Task.CompletedTask;
        }

        return ExpandRowAsync(row);
    }

    /// <summary>Right arrow: expand, or select the first child of an expanded row.</summary>
    public Task ExpandOrSelectFirstChildAsync()
    {
        if (SelectedRow is not FlatTreeNodeRow row)
        {
            return Task.CompletedTask;
        }

        if (row.HasChildren && !row.IsExpanded)
        {
            return ExpandRowAsync(row);
        }

        var index = Rows.IndexOf(row);
        if (row.IsExpanded && index >= 0 && index + 1 < Rows.Count && Rows[index + 1].Parent == row)
        {
            SelectedRow = Rows[index + 1];
        }

        return Task.CompletedTask;
    }

    /// <summary>Left arrow: collapse, or select the parent.</summary>
    public void CollapseOrSelectParent()
    {
        if (SelectedRow is FlatTreeNodeRow { IsExpanded: true } row)
        {
            CollapseRow(row);
        }
        else if (SelectedRow?.Parent is { } parent)
        {
            SelectedRow = parent;
        }
    }

    /// <summary>Enter: open the selected node pinned, or retry a failed load.</summary>
    public Task ActivateSelectedAsync()
    {
        switch (SelectedRow)
        {
            case FlatTreeErrorRow error:
                return error.RetryCommand.ExecuteAsync(null);
            case { } row:
                Activate(row, pin: true);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>F5: reload the selected row's children, or its parent's when it is collapsed.</summary>
    public Task RefreshSelectedAsync() => SelectedRow switch
    {
        FlatTreeNodeRow { IsExpanded: true } row => RefreshRowAsync(row),
        { Parent: { } parent } => RefreshRowAsync(parent),
        _ => Task.CompletedTask,
    };

    /// <summary>Raises the typed Activated event for node rows; error rows ignore it.</summary>
    public abstract void Activate(FlatTreeRow row, bool pin);

    protected abstract Task ExpandRowAsync(FlatTreeNodeRow row);

    protected abstract void CollapseRow(FlatTreeNodeRow row);

    protected abstract Task RefreshRowAsync(FlatTreeNodeRow row);

    protected void RequestScrollIntoView(FlatTreeRow row) => ScrollIntoViewRequested?.Invoke(this, row);
}

/// <summary>
/// The tree over <typeparamref name="TNode"/>. Children load on a background thread when a row expands; collapsed
/// rows keep them, so re-expanding is instant and refreshes in the background. Reloads match children by identity
/// and keep their expansion; only rows that changed leave the list.
/// </summary>
public sealed class FlatTreeViewModel<TNode> : FlatTreeViewModel
    where TNode : notnull
{
    private readonly Func<TNode, CancellationToken, Task<IReadOnlyList<TNode>>> _loadChildren;
    private readonly Func<TNode, CancellationToken, Task<IReadOnlyList<TNode>?>>? _loadCachedChildren;
    private readonly Func<TNode, bool> _hasChildren;
    private readonly IEqualityComparer<TNode> _identity;
    private List<FlatTreeRow<TNode>> _roots = [];

    /// <param name="loadChildren">Runs on the thread pool; an exception shows an error row with Retry.</param>
    /// <param name="hasChildren">Whether a node gets a chevron.</param>
    /// <param name="identity">Matches nodes across reloads and in <see cref="RevealAsync"/>; default equality if null.</param>
    /// <param name="loadCachedChildren">
    /// Optional stale-while-revalidate source: on a first expand it is shown before <paramref name="loadChildren"/>
    /// runs, then the fresh result replaces it in place.
    /// </param>
    public FlatTreeViewModel(
        Func<TNode, CancellationToken, Task<IReadOnlyList<TNode>>> loadChildren,
        Func<TNode, bool> hasChildren,
        IEqualityComparer<TNode>? identity = null,
        Func<TNode, CancellationToken, Task<IReadOnlyList<TNode>?>>? loadCachedChildren = null)
    {
        _loadChildren = loadChildren;
        _hasChildren = hasChildren;
        _identity = identity ?? EqualityComparer<TNode>.Default;
        _loadCachedChildren = loadCachedChildren;
    }

    public event EventHandler<FlatTreeActivatedEventArgs<TNode>>? Activated;

    public IReadOnlyList<FlatTreeRow<TNode>> Roots => _roots;

    /// <summary>Sets the top-level nodes. Roots that match existing ones keep their rows and expansion.</summary>
    public void SetRoots(IReadOnlyList<TNode> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        Reconcile(null, roots);
    }

    /// <summary>Drops every row and cancels every load (e.g. the connection changed).</summary>
    public void Clear()
    {
        foreach (var root in _roots)
        {
            Detach(root);
        }

        _roots = [];
        Rows.ReplaceAll([]);
        SelectedRow = null;
    }

    /// <summary>Completes when the children are shown, or at once when cached children were shown.</summary>
    public Task ExpandAsync(FlatTreeRow<TNode> row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.HasChildren || !IsShown(row))
        {
            return Task.CompletedTask;
        }

        if (row.IsExpanded)
        {
            return row.LoadTask ?? Task.CompletedTask;
        }

        row.IsExpanded = true;
        if (row.Children is { } cached)
        {
            var block = new List<FlatTreeRow>();
            AppendVisible(block, cached);
            Rows.InsertRange(Rows.IndexOf(row) + 1, block);
            _ = LoadChildrenAsync(row);
            return Task.CompletedTask;
        }

        return LoadChildrenAsync(row);
    }

    /// <summary>Hides the children (kept for re-expanding) and cancels the row's load.</summary>
    public void Collapse(FlatTreeRow<TNode> row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsExpanded)
        {
            return;
        }

        var index = IsShown(row) ? Rows.IndexOf(row) : -1;
        CancelLoad(row);
        row.IsExpanded = false;
        row.ErrorRow = null;
        RemoveBlock(index);
    }

    /// <summary>Reloads the children of an expanded row in place.</summary>
    public Task RefreshAsync(FlatTreeRow<TNode> row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.IsExpanded && IsShown(row) ? LoadChildrenAsync(row) : Task.CompletedTask;
    }

    /// <summary>
    /// Expands each level of <paramref name="pathFromRoot"/> (awaiting loads), then selects the last node and asks
    /// the view to scroll to it. False when a node is not found or a level fails to load.
    /// </summary>
    public async Task<bool> RevealAsync(IReadOnlyList<TNode> pathFromRoot)
    {
        ArgumentNullException.ThrowIfNull(pathFromRoot);
        FlatTreeRow<TNode>? row = null;
        IReadOnlyList<FlatTreeRow<TNode>> level = _roots;
        for (var i = 0; i < pathFromRoot.Count; i++)
        {
            var wanted = pathFromRoot[i];
            row = level.FirstOrDefault(r => _identity.Equals(r.Node, wanted));
            if (row is null)
            {
                return false;
            }

            if (i == pathFromRoot.Count - 1)
            {
                break;
            }

            await ExpandAsync(row);
            if (!row.IsExpanded || row.Children is not { } children)
            {
                return false;
            }

            level = children;
        }

        if (row is null)
        {
            return false;
        }

        SelectedRow = row;
        RequestScrollIntoView(row);
        return true;
    }

    public override void Activate(FlatTreeRow row, bool pin)
    {
        if (row is FlatTreeRow<TNode> nodeRow)
        {
            Activated?.Invoke(this, new FlatTreeActivatedEventArgs<TNode>(nodeRow.Node, pin));
        }
    }

    protected override Task ExpandRowAsync(FlatTreeNodeRow row) => ExpandAsync((FlatTreeRow<TNode>)row);

    protected override void CollapseRow(FlatTreeNodeRow row) => Collapse((FlatTreeRow<TNode>)row);

    protected override Task RefreshRowAsync(FlatTreeNodeRow row) => RefreshAsync((FlatTreeRow<TNode>)row);

    private Task LoadChildrenAsync(FlatTreeRow<TNode> row)
    {
        CancelLoad(row);
        RemoveErrorRow(row);
        var cts = new CancellationTokenSource();
        row.LoadCts = cts;
        row.IsLoading = row.Children is null;
        var task = RunLoadAsync(row, cts);
        if (row.LoadCts == cts)
        {
            row.LoadTask = task;
        }

        return task;
    }

    private async Task RunLoadAsync(FlatTreeRow<TNode> row, CancellationTokenSource cts)
    {
        IReadOnlyList<TNode>? nodes = null;
        string? error = null;
        var hadCached = false;
        try
        {
            var node = row.Node;
            if (_loadCachedChildren is not null && row.Children is null)
            {
                var cached = await Task.Run(() => _loadCachedChildren(node, cts.Token), cts.Token);
                if (cached is { Count: > 0 } && row.LoadCts == cts)
                {
                    hadCached = true;
                    row.IsLoading = false;
                    if (row.IsExpanded && IsShown(row))
                    {
                        Reconcile(row, cached);
                    }
                }
            }

            nodes = await Task.Run(() => _loadChildren(node, cts.Token), cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            error = e.Message;
        }

        var current = row.LoadCts == cts;
        cts.Dispose();
        if (!current)
        {
            return;
        }

        row.LoadCts = null;
        row.LoadTask = null;
        row.IsLoading = false;
        if (!row.IsExpanded || !IsShown(row))
        {
            return;
        }

        if (error is not null)
        {
            // A failed refresh keeps the cached children rather than replacing them with an error row.
            if (!hadCached)
            {
                ShowError(row, error);
            }
        }
        else if (nodes is not null)
        {
            Reconcile(row, nodes);
        }
    }

    private void Reconcile(FlatTreeRow<TNode>? parent, IReadOnlyList<TNode> nodes)
    {
        var old = parent is null ? _roots : parent.Children ?? [];
        var byIdentity = new Dictionary<TNode, FlatTreeRow<TNode>>(_identity);
        foreach (var row in old)
        {
            byIdentity.TryAdd(row.Node, row);
        }

        var fresh = new List<FlatTreeRow<TNode>>(nodes.Count);
        foreach (var node in nodes)
        {
            if (byIdentity.Remove(node, out var existing))
            {
                existing.Node = node;
                existing.HasChildren = _hasChildren(node);
                if (!existing.HasChildren)
                {
                    CancelLoad(existing);
                    existing.IsExpanded = false;
                    existing.Children = null;
                    existing.ErrorRow = null;
                }

                fresh.Add(existing);
            }
            else
            {
                fresh.Add(new FlatTreeRow<TNode>(parent, node, _hasChildren(node)));
            }
        }

        foreach (var gone in byIdentity.Values)
        {
            Detach(gone);
        }

        if (parent is null)
        {
            _roots = fresh;
        }
        else
        {
            parent.Children = fresh;
        }

        int start;
        int end;
        if (parent is null)
        {
            start = 0;
            end = Rows.Count;
        }
        else
        {
            var index = parent.IsExpanded && IsShown(parent) ? Rows.IndexOf(parent) : -1;
            if (index < 0)
            {
                return;
            }

            start = index + 1;
            end = BlockEnd(index);
        }

        var block = new List<FlatTreeRow>(fresh.Count);
        if (parent?.ErrorRow is { } error)
        {
            block.Add(error);
        }

        AppendVisible(block, fresh);
        ReplaceRange(start, end, block);
        if (SelectedRow is { } selected && !IsShown(selected))
        {
            SelectedRow = parent;
        }
    }

    // One remove and one insert at most: rows shared at both ends of the old and new blocks stay in place.
    private void ReplaceRange(int start, int end, List<FlatTreeRow> block)
    {
        var oldCount = end - start;
        var prefix = 0;
        while (prefix < oldCount && prefix < block.Count && ReferenceEquals(Rows[start + prefix], block[prefix]))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldCount - prefix && suffix < block.Count - prefix
               && ReferenceEquals(Rows[end - 1 - suffix], block[block.Count - 1 - suffix]))
        {
            suffix++;
        }

        Rows.RemoveRange(start + prefix, oldCount - prefix - suffix);
        Rows.InsertRange(start + prefix, block.GetRange(prefix, block.Count - prefix - suffix));
    }

    // Removes the rows below Rows[index]; hidden rows still loading or failed go back to collapsed.
    private void RemoveBlock(int index)
    {
        if (index < 0)
        {
            return;
        }

        var end = BlockEnd(index);
        var selectedHidden = false;
        for (var i = index + 1; i < end; i++)
        {
            selectedHidden |= ReferenceEquals(Rows[i], SelectedRow);
            if (Rows[i] is FlatTreeRow<TNode> { IsExpanded: true } hidden && (hidden.LoadCts is not null || hidden.Children is null))
            {
                CancelLoad(hidden);
                if (hidden.Children is null)
                {
                    hidden.IsExpanded = false;
                    hidden.ErrorRow = null;
                }
            }
        }

        Rows.RemoveRange(index + 1, end - index - 1);
        if (selectedHidden)
        {
            SelectedRow = Rows[index];
        }
    }

    private int BlockEnd(int index)
    {
        var depth = Rows[index].Depth;
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Depth > depth)
        {
            end++;
        }

        return end;
    }

    private void ShowError(FlatTreeRow<TNode> row, string message)
    {
        var error = new FlatTreeErrorRow(row, message, new AsyncRelayCommand(() => LoadChildrenAsync(row)));
        row.ErrorRow = error;
        Rows.Insert(Rows.IndexOf(row) + 1, error);
    }

    private void RemoveErrorRow(FlatTreeRow<TNode> row)
    {
        if (row.ErrorRow is not { } error)
        {
            return;
        }

        row.ErrorRow = null;
        var index = Rows.IndexOf(error);
        if (index >= 0)
        {
            Rows.RemoveAt(index);
        }

        if (ReferenceEquals(SelectedRow, error))
        {
            SelectedRow = row;
        }
    }

    private static void AppendVisible(List<FlatTreeRow> block, List<FlatTreeRow<TNode>> rows)
    {
        foreach (var row in rows)
        {
            block.Add(row);
            if (!row.IsExpanded)
            {
                continue;
            }

            if (row.ErrorRow is { } error)
            {
                block.Add(error);
            }

            if (row.Children is { } children)
            {
                AppendVisible(block, children);
            }
        }
    }

    // In the list: attached, and every ancestor expanded.
    private static bool IsShown(FlatTreeRow row)
    {
        if (row is FlatTreeErrorRow error)
        {
            return error.Parent is FlatTreeRow<TNode> owner && ReferenceEquals(owner.ErrorRow, error) && IsShown(owner);
        }

        for (var r = row as FlatTreeRow<TNode>; r is not null; r = r.Parent)
        {
            if (r.IsDetached || r.Parent is { IsExpanded: false })
            {
                return false;
            }
        }

        return true;
    }

    private static void Detach(FlatTreeRow<TNode> row)
    {
        row.IsDetached = true;
        CancelTree(row);
    }

    private static void CancelTree(FlatTreeRow<TNode> row)
    {
        CancelLoad(row);
        if (row is { IsExpanded: true, Children: { } children })
        {
            foreach (var child in children)
            {
                CancelTree(child);
            }
        }
    }

    private static void CancelLoad(FlatTreeRow<TNode> row)
    {
        if (row.LoadCts is not { } cts)
        {
            return;
        }

        row.LoadCts = null;
        row.LoadTask = null;
        row.IsLoading = false;
        cts.Cancel();
    }
}
