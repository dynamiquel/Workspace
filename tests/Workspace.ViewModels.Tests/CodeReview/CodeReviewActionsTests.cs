using Workspace.Core.Models;
using Workspace.ViewModels.CodeReview;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.CodeReview;

public sealed class CodeReviewActionsTests
{
    [Fact]
    public async Task Refresh_ServerWithoutProperty_IsUnavailable()
    {
        using var harness = await ReadyAsync();
        harness.CodeReviewService.Url = null;
        var actions = harness.CodeReview;

        await actions.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.False(actions.IsAvailable);
        Assert.Null(actions.CodeReviewUrl);
    }

    [Fact]
    public async Task OpenReview_ExistingReview_OpensTheBrowser()
    {
        using var harness = await ReadyAsync();
        harness.CodeReviewService.Url = "https://codereview.example.com/";
        harness.CodeReviewService.Review = 55;
        var actions = harness.CodeReview;
        await actions.RefreshAsync(TestContext.Current.CancellationToken);

        await actions.OpenReviewAsync(9, TestContext.Current.CancellationToken);

        Assert.Equal([9], harness.CodeReviewService.Found);
        Assert.Equal("https://codereview.example.com/reviews/55", Assert.Single(harness.Platform.OpenedUrls));
        Assert.Empty(harness.CodeReviewService.Created);
    }

    [Fact]
    public async Task OpenReview_NoReview_OffersToCreateThenShelvesAndOpens()
    {
        using var harness = await ReadyAsync();
        harness.CodeReviewService.Url = "https://codereview.example.com/";
        harness.CodeReviewService.Review = null;
        harness.Dialogs.Confirm = true;
        harness.Changelists.PendingFiles = (_, change, _) => Task.FromResult(new ChangelistFiles(
            new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work", ChangelistStatus.Pending, false),
            [Opened("//demo/Dev/Source/A.cpp", 9)],
            []));
        var actions = harness.CodeReview;
        await actions.RefreshAsync(TestContext.Current.CancellationToken);

        await actions.OpenReviewAsync(9, TestContext.Current.CancellationToken);

        Assert.Equal((9, (IReadOnlyList<string>?)null), Assert.Single(harness.Changelists.Shelves));
        Assert.Equal((9, (string?)null), Assert.Single(harness.CodeReviewService.Created));
        Assert.Equal("https://codereview.example.com/reviews/77", Assert.Single(harness.Platform.OpenedUrls));
    }

    [Fact]
    public async Task CreateReview_AlreadyShelved_DoesNotShelveAgain()
    {
        using var harness = await ReadyAsync();
        harness.CodeReviewService.Url = "https://codereview.example.com";
        var path = "//demo/Dev/Source/A.cpp";
        harness.Changelists.PendingFiles = (_, change, _) => Task.FromResult(new ChangelistFiles(
            new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work", ChangelistStatus.Pending, true),
            [Opened(path, 9)],
            [new ShelvedFile(path, "edit", "text", "ABC", 1)]));
        var actions = harness.CodeReview;
        await actions.RefreshAsync(TestContext.Current.CancellationToken);

        await actions.CreateReviewAsync(9, "A review", TestContext.Current.CancellationToken);

        Assert.Empty(harness.Changelists.Shelves);
        Assert.Equal((9, "A review"), Assert.Single(harness.CodeReviewService.Created));
        Assert.Equal("https://codereview.example.com/reviews/77", Assert.Single(harness.Platform.OpenedUrls));
    }

    private static async Task<SessionHarness> ReadyAsync()
    {
        var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        return harness;
    }

    private static FileState Opened(string depotPath, int change) => new(
        depotPath, null, "/ws/A.cpp", 1, 1, "edit", "text", 1, "edit", change, "text",
        NeedsResolve: false, OurLock: false, LockedByOther: false, OtherOpenedBy: [], MovedFrom: null);
}
