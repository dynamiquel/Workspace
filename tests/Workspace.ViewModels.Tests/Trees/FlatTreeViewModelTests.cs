using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Tests.Trees;

public sealed class FlatTreeViewModelTests
{
    private readonly FakeTree _source = new()
    {
        ["a"] = ["a/1", "a/2"],
        ["a/1"] = ["a/1/x"],
        ["b"] = [],
    };

    private readonly List<NotifyCollectionChangedEventArgs> _changes = [];

    [Fact]
    public async Task Expand_InsertsTheChildrenAfterTheParentInOneBatch()
    {
        var tree = Create();
        _changes.Clear();

        await tree.ExpandAsync(Row(tree, "a"));

        Assert.Equal(["a", "a/1", "a/2", "b"], Nodes(tree));
        Assert.Equal([0, 1, 1, 0], tree.Rows.Select(r => r.Depth));
        Assert.Equal(FlatTreeRow.IndentWidth, tree.Rows[1].Indent);
        var add = Assert.Single(_changes);
        Assert.Equal((NotifyCollectionChangedAction.Add, 1, 2), (add.Action, add.NewStartingIndex, add.NewItems!.Count));
        Assert.True(Row(tree, "a").IsExpanded);
        Assert.False(Row(tree, "a/2").HasChildren);
        Assert.False(Row(tree, "a/2").ShowChevron);
    }

    [Fact]
    public async Task Collapse_RemovesTheWholeBlock_ReexpandShowsTheCacheThenRefreshes()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        await tree.ExpandAsync(Row(tree, "a/1"));
        Assert.Equal(["a", "a/1", "a/1/x", "a/2", "b"], Nodes(tree));
        _changes.Clear();

        tree.Collapse(Row(tree, "a"));

        Assert.Equal(["a", "b"], Nodes(tree));
        var remove = Assert.Single(_changes);
        Assert.Equal((NotifyCollectionChangedAction.Remove, 1, 3), (remove.Action, remove.OldStartingIndex, remove.OldItems!.Count));

        _source.Gate("a");
        var calls = _source.Calls.Count;
        var expanding = tree.ExpandAsync(Row(tree, "a"));

        // Instant from the cache, with a/1 still expanded; the refresh runs behind it without a spinner.
        Assert.True(expanding.IsCompleted);
        Assert.Equal(["a", "a/1", "a/1/x", "a/2", "b"], Nodes(tree));
        Assert.False(Row(tree, "a").IsLoading);
        await Wait.UntilAsync(() => _source.Calls.Count == calls + 1);
        _source.Release("a");
    }

    [Fact]
    public async Task Refresh_ChangesOnlyTheDifferencesAndKeepsExpansion()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        await tree.ExpandAsync(Row(tree, "a/1"));
        var kept = Row(tree, "a/1");
        _source["a"] = ["a/1", "a/3"];
        _changes.Clear();

        await tree.RefreshAsync(Row(tree, "a"));

        Assert.Equal(["a", "a/1", "a/1/x", "a/3", "b"], Nodes(tree));
        Assert.Same(kept, Row(tree, "a/1"));
        Assert.Equal([NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add], _changes.Select(c => c.Action));
        Assert.All(_changes, c => Assert.Single((c.NewItems ?? c.OldItems)!));
    }

    [Fact]
    public async Task SetRoots_KeepsExpandedRootsThatStillExist()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));

        tree.SetRoots(["a", "c"]);

        Assert.Equal(["a", "a/1", "a/2", "c"], Nodes(tree));

        tree.Clear();
        Assert.Empty(tree.Rows);
        Assert.Empty(tree.Roots);
    }

    [Fact]
    public async Task LoadError_ShowsAnErrorRowAndRetryLoads()
    {
        var tree = Create();
        _source.Failures["a"] = new IOException("The server went away.");

        await tree.ExpandAsync(Row(tree, "a"));

        var error = Assert.IsType<FlatTreeErrorRow>(tree.Rows[1]);
        Assert.Equal("The server went away.", error.Message);
        Assert.Equal(1, error.Depth);
        Assert.Same(Row(tree, "a"), error.Parent);
        Assert.True(Row(tree, "a").IsExpanded);
        Assert.False(Row(tree, "a").IsLoading);

        _source.Failures.Clear();
        tree.SelectedRow = error;
        await tree.ActivateSelectedAsync();

        Assert.Equal(["a", "a/1", "a/2", "b"], Nodes(tree));
        Assert.Same(Row(tree, "a"), tree.SelectedRow);
    }

    [Fact]
    public async Task Collapse_ErrorThenReexpand_LoadsAgain()
    {
        var tree = Create();
        _source.Failures["a"] = new IOException("No.");
        await tree.ExpandAsync(Row(tree, "a"));
        tree.Collapse(Row(tree, "a"));
        Assert.Equal(["a", "b"], Nodes(tree));
        _source.Failures.Clear();

        await tree.ExpandAsync(Row(tree, "a"));

        Assert.Equal(["a", "a/1", "a/2", "b"], Nodes(tree));
    }

    [Fact]
    public async Task CollapseDuringLoad_CancelsTheLoad()
    {
        var tree = Create();
        _source.Gate("a");

        var expanding = tree.ExpandAsync(Row(tree, "a"));
        await Wait.UntilAsync(() => _source.Tokens.ContainsKey("a"));
        Assert.True(Row(tree, "a").IsLoading);
        Assert.False(Row(tree, "a").ShowChevron);

        tree.Collapse(Row(tree, "a"));

        Assert.True(_source.Tokens["a"].IsCancellationRequested);
        Assert.False(Row(tree, "a").IsLoading);
        Assert.False(Row(tree, "a").IsExpanded);
        await expanding;
        Assert.Equal(["a", "b"], Nodes(tree));

        // Nothing was cached, so the next expand loads.
        _source.Release("a");
        await tree.ExpandAsync(Row(tree, "a"));
        Assert.Equal(["a", "a/1", "a/2", "b"], Nodes(tree));
    }

    [Fact]
    public async Task CollapseParent_CancelsAHiddenChildLoad()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        _source.Gate("a/1");
        var child = Row(tree, "a/1");
        var expanding = tree.ExpandAsync(child);
        await Wait.UntilAsync(() => _source.Tokens.ContainsKey("a/1"));

        tree.Collapse(Row(tree, "a"));
        await expanding;

        Assert.True(_source.Tokens["a/1"].IsCancellationRequested);
        Assert.False(child.IsExpanded);
        Assert.False(child.IsLoading);
    }

    [Fact]
    public async Task Reveal_ExpandsEachLevelSelectsAndScrolls()
    {
        var tree = Create();
        var scrolled = new List<FlatTreeRow>();
        tree.ScrollIntoViewRequested += (_, row) => scrolled.Add(row);

        Assert.True(await tree.RevealAsync(["a", "a/1", "a/1/x"]));

        Assert.Equal(["a", "a/1", "a/1/x", "a/2", "b"], Nodes(tree));
        var selected = Assert.IsType<FlatTreeRow<string>>(tree.SelectedRow);
        Assert.Equal("a/1/x", selected.Node);
        Assert.Equal([selected], scrolled);

        Assert.False(await tree.RevealAsync(["a", "a/9"]));
        Assert.False(await tree.RevealAsync(["z"]));
    }

    [Fact]
    public async Task Reveal_LevelFails_ReturnsFalse()
    {
        var tree = Create();
        _source.Failures["a"] = new IOException("No.");

        Assert.False(await tree.RevealAsync(["a", "a/1"]));
    }

    [Fact]
    public async Task Keyboard_RightLeftEnter()
    {
        var tree = Create();
        var activated = new List<(string, bool)>();
        tree.Activated += (_, e) => activated.Add((e.Node, e.Pin));
        tree.SelectedRow = Row(tree, "a");

        await tree.ExpandOrSelectFirstChildAsync();
        Assert.True(Row(tree, "a").IsExpanded);
        await tree.ExpandOrSelectFirstChildAsync();
        Assert.Same(Row(tree, "a/1"), tree.SelectedRow);

        tree.CollapseOrSelectParent();
        Assert.Same(Row(tree, "a"), tree.SelectedRow);
        tree.CollapseOrSelectParent();
        Assert.False(Row(tree, "a").IsExpanded);

        await tree.ActivateSelectedAsync();
        tree.Activate(Row(tree, "b"), pin: false);
        Assert.Equal([("a", true), ("b", false)], activated);
    }

    [Fact]
    public async Task Collapse_SelectionInsideMovesToTheCollapsedRow()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        tree.SelectedRow = Row(tree, "a/2");

        tree.Collapse(Row(tree, "a"));

        Assert.Same(Row(tree, "a"), tree.SelectedRow);
    }

    [Fact]
    public async Task Refresh_RemovedSelectedRow_SelectsTheParent()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        tree.SelectedRow = Row(tree, "a/2");
        _source["a"] = ["a/1"];

        await tree.RefreshAsync(Row(tree, "a"));

        Assert.Same(Row(tree, "a"), tree.SelectedRow);
    }

    [Fact]
    public async Task RefreshSelected_ReloadsTheParentOfACollapsedRow()
    {
        var tree = Create();
        await tree.ExpandAsync(Row(tree, "a"));
        tree.SelectedRow = Row(tree, "a/2");
        _source["a"] = ["a/1", "a/2", "a/4"];

        await tree.RefreshSelectedAsync();

        Assert.Equal(["a", "a/1", "a/2", "a/4", "b"], Nodes(tree));
    }

    [Fact]
    public async Task HundredThousandChildren_ExpandUnder300Ms()
    {
        var children = Enumerable.Range(0, 100_000).Select(i => $"big/{i:D6}").ToList();
        _source["big"] = children;
        var tree = Create("big");
        await tree.ExpandAsync(Row(tree, "a"));

        var watch = Stopwatch.StartNew();
        await tree.ExpandAsync(Row(tree, "big"));
        watch.Stop();

        Assert.Equal(100_000 + 5, tree.Rows.Count);
        Assert.True(watch.ElapsedMilliseconds < 300, $"Took {watch.ElapsedMilliseconds} ms");

        watch.Restart();
        tree.Collapse(Row(tree, "big"));
        Assert.True(watch.ElapsedMilliseconds < 300, $"Collapse took {watch.ElapsedMilliseconds} ms");
    }

    private FlatTreeViewModel<string> Create(params string[] extraRoots)
    {
        var tree = new FlatTreeViewModel<string>(_source.LoadAsync, node => _source.ContainsKey(node), StringComparer.Ordinal);
        tree.SetRoots(["a", .. extraRoots, "b"]);
        tree.Rows.CollectionChanged += (_, e) => _changes.Add(e);
        return tree;
    }

    private static FlatTreeRow<string> Row(FlatTreeViewModel<string> tree, string node) =>
        tree.Rows.OfType<FlatTreeRow<string>>().Single(r => r.Node == node);

    private static List<string> Nodes(FlatTreeViewModel<string> tree) =>
        [.. tree.Rows.Select(r => r is FlatTreeRow<string> row ? row.Node : "!error")];

    /// <summary>Children by node; a node with an entry has children. Loads can be gated or made to fail.</summary>
    private sealed class FakeTree : Dictionary<string, List<string>>
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new();

        public ConcurrentQueue<string> Calls { get; } = new();

        public ConcurrentDictionary<string, CancellationToken> Tokens { get; } = new();

        public ConcurrentDictionary<string, Exception> Failures { get; } = new();

        public void Gate(string node) => _gates[node] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release(string node)
        {
            if (_gates.TryRemove(node, out var gate))
            {
                gate.SetResult();
            }
        }

        public async Task<IReadOnlyList<string>> LoadAsync(string node, CancellationToken ct)
        {
            Calls.Enqueue(node);
            Tokens[node] = ct;
            if (_gates.TryGetValue(node, out var gate))
            {
                await gate.Task.WaitAsync(ct);
            }

            if (Failures.TryGetValue(node, out var failure))
            {
                throw failure;
            }

            return [.. this[node]];
        }
    }
}
