using Workspace.ViewModels.Documents;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class HistoryTableViewModelTests
{
    [Fact]
    public async Task LoadMore_AppendsOnlyRowsThatWereNotSeen()
    {
        var pages = new Func<int?, IReadOnlyList<HistoryRow>>(before => before switch
        {
            null => [Row(5), Row(4)],
            4 => [Row(4), Row(3)],
            3 => [Row(2)],
            _ => [],
        });
        var table = new HistoryTableViewModel(
            (before, _) => Task.FromResult(pages(before)),
            row => row.Change,
            pageSize: 2);

        await table.LoadAsync(TestContext.Current.CancellationToken);
        await table.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal([5, 4, 3], table.Rows.Select(row => row.Change));
        Assert.True(table.CanLoadMore);

        await table.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal([5, 4, 3, 2], table.Rows.Select(row => row.Change));
        Assert.False(table.CanLoadMore);
    }

    [Fact]
    public async Task LoadMore_FullPageOfDuplicates_StopsInsteadOfLooping()
    {
        var table = new HistoryTableViewModel(
            (before, _) => Task.FromResult<IReadOnlyList<HistoryRow>>(before is null ? [Row(2), Row(1)] : [Row(1), Row(2)]),
            row => row.Change,
            pageSize: 2);

        await table.LoadAsync(TestContext.Current.CancellationToken);
        await table.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal([2, 1], table.Rows.Select(row => row.Change));
        Assert.False(table.CanLoadMore);
    }

    [Fact]
    public async Task Load_ShowsTheErrorAndKeepsTheRetryPath()
    {
        var table = new HistoryTableViewModel(
            (_, _) => throw new InvalidOperationException("server said no"),
            row => row.Change);

        await table.LoadAsync(TestContext.Current.CancellationToken);

        Assert.True(table.HasError);
        Assert.Equal("server said no", table.ErrorMessage);
        Assert.False(table.IsLoading);
        Assert.False(table.ShowEmpty);
    }

    private static HistoryRow Row(int change) =>
        new(change, null, DateTimeOffset.UnixEpoch, "bob", "", $"Change {change}");
}
