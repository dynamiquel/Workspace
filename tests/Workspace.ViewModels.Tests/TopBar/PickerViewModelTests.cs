using Workspace.ViewModels.TopBar;

namespace Workspace.ViewModels.Tests.TopBar;

public sealed class PickerViewModelTests
{
    private readonly List<PickerItemViewModel> _picked = [];

    [Fact]
    public async Task Filter_EveryTermMustMatchTitleOrDetail()
    {
        var picker = Create(Item("bob-dev", "//demo/Dev - D:/ws/dev"), Item("bob-main", "//demo/Main - D:/ws/main"), Item("alice-dev", null));
        await picker.OpenAsync();

        picker.Filter = "DEV  bob";
        Assert.Equal(["bob-dev"], picker.Visible.Select(i => i.Title));

        picker.Filter = "ws/main";
        Assert.Equal(["bob-main"], picker.Visible.Select(i => i.Title));

        picker.Filter = "nothing";
        Assert.True(picker.ShowEmpty);
        Assert.Equal("No matches.", picker.EmptyText);

        picker.Filter = " ";
        Assert.Equal(3, picker.Visible.Count);
    }

    [Fact]
    public async Task Option_ShowsOptionalRowsOnlyWhenChecked()
    {
        var remote = new PickerItemViewModel("far-dev", null, "far-dev", isCurrent: false) { IsOptional = true };
        var picker = Create(remote);
        await picker.OpenAsync();

        Assert.True(picker.ShowEmpty);
        Assert.Equal("Nothing to show; check \"Include more\" to see more.", picker.EmptyText);

        picker.IsOptionChecked = true;
        Assert.Equal([remote], picker.Visible);

        picker.Filter = "zzz";
        Assert.Equal("No matches.", picker.EmptyText);
    }

    [Fact]
    public async Task Tree_ChildrenStayHiddenUntilTheParentExpands()
    {
        var root = Item("//demo/Main", "mainline");
        var child = Item("//demo/Main/Dev", "development");
        root.AddChild(child);
        var picker = Create(root);
        await picker.OpenAsync();

        Assert.Equal([root], picker.Visible);
        Assert.Equal(0, root.Depth);
        Assert.False(root.IsExpanded);

        root.IsExpanded = true;

        Assert.Equal([root, child], picker.Visible);
        Assert.Equal(1, child.Depth);
        Assert.Equal(16, child.Indent);
    }

    [Fact]
    public async Task Tree_ExpandsThePathToTheCurrentItem()
    {
        var root = Item("//demo/Main", "mainline");
        var child = new PickerItemViewModel("//demo/Main/Dev", "development", "dev", isCurrent: true);
        root.AddChild(child);
        var picker = Create(root);
        await picker.OpenAsync();

        Assert.True(root.IsExpanded);
        Assert.Equal([root, child], picker.Visible);
    }

    [Fact]
    public async Task Filter_KeepsTheAncestorsOfMatchingChildren()
    {
        var root = Item("//demo/Main", "mainline");
        var child = Item("//demo/Main/Dev", "development");
        root.AddChild(child);
        var picker = Create(root);
        await picker.OpenAsync();

        picker.Filter = "dev";

        Assert.Equal([root, child], picker.Visible);
        Assert.True(root.IsExpanded);
    }

    [Fact]
    public async Task Open_ClearsTheFilter()
    {
        var picker = Create(Item("a", null), Item("b", null));
        await picker.OpenAsync();
        picker.Filter = "a";

        await picker.OpenAsync();

        Assert.Equal("", picker.Filter);
        Assert.Equal(2, picker.Visible.Count);
    }

    [Fact]
    public async Task PickNull_PicksTheFirstVisibleRowAndClosesThePopup()
    {
        var picker = Create(Item("alpha", null), Item("beta", null));
        var closes = 0;
        picker.CloseRequested += (_, _) => closes++;
        await picker.OpenAsync();
        picker.Filter = "be";

        await picker.PickAsync(null);

        Assert.Equal("beta", Assert.Single(_picked).Title);
        Assert.Equal(1, closes);
    }

    [Fact]
    public async Task PickNull_NoRows_DoesNothing()
    {
        var picker = Create();
        await picker.OpenAsync();

        await picker.PickAsync(null);

        Assert.Empty(_picked);
        Assert.Equal("Nothing to show.", picker.EmptyText);
    }

    [Fact]
    public async Task Reopen_CancelsTheEarlierLoad()
    {
        var tokens = new List<CancellationToken>();
        var picker = new PickerViewModel("Filter", async (_, ct) =>
        {
            tokens.Add(ct);
            await Task.Delay(Timeout.Infinite, ct);
        }, _ => Task.CompletedTask);

        var first = picker.OpenAsync();
        var second = picker.OpenAsync();
        await first;

        Assert.True(tokens[0].IsCancellationRequested);
        Assert.True(picker.IsLoading);
        Assert.False(second.IsCompleted);
    }

    private PickerViewModel Create(params PickerItemViewModel[] items) =>
        new("Filter", (picker, _) =>
        {
            picker.SetItems(items);
            return Task.CompletedTask;
        }, item =>
        {
            _picked.Add(item);
            return Task.CompletedTask;
        })
        {
            OptionText = "Include more",
        };

    private static PickerItemViewModel Item(string title, string? detail) => new(title, detail, title, isCurrent: false);
}
