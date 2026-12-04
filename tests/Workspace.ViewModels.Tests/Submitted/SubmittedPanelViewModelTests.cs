using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Submitted;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Submitted;

public sealed class SubmittedPanelViewModelTests
{
    [Fact]
    public async Task Refresh_LoadsTheFirstPageAndLoadMoreAppends()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var first = Enumerable.Range(0, SubmittedPanelViewModel.PageSize)
            .Select(index => Summary(100 - index))
            .ToList();
        var second = new[] { Summary(50), Summary(49) };
        harness.Changelists.Submitted = (_, _, before, _, _) =>
            Task.FromResult<IReadOnlyList<ChangelistSummary>>(before is null ? first : second);
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var panel = harness.CreateSubmittedPanel(documents);
        try
        {
            panel.UserFilterText = "bob";
            await panel.RefreshAsync(TestContext.Current.CancellationToken);

            Assert.Equal(SubmittedPanelViewModel.PageSize, panel.Cards.Count);
            Assert.True(panel.CanLoadMore);
            Assert.Equal("bob", panel.UserFilterText);

            await panel.LoadMoreCommand.ExecuteAsync(null);

            Assert.Equal(SubmittedPanelViewModel.PageSize + 2, panel.Cards.Count);
            Assert.False(panel.CanLoadMore);
            Assert.Equal((string?)"bob", harness.Changelists.SubmittedCalls[0].User);
            Assert.Equal(51, harness.Changelists.SubmittedCalls[^1].Before);
        }
        finally
        {
            panel.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task Filters_EmptyUsernameMeansEveryone()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.Submitted = (_, _, _, _, _) =>
            Task.FromResult<IReadOnlyList<ChangelistSummary>>([]);
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var panel = harness.CreateSubmittedPanel(documents);
        try
        {
            panel.UserFilterText = "bob";
            await panel.ApplyUserFilterCommand.ExecuteAsync(null);
            Assert.Equal("bob", harness.Changelists.SubmittedCalls[^1].User);

            panel.UserFilterText = "";
            await panel.ApplyUserFilterCommand.ExecuteAsync(null);
            Assert.Null(harness.Changelists.SubmittedCalls[^1].User);

            panel.UserFilterText = "carol";
            await panel.ApplyUserFilterCommand.ExecuteAsync(null);
            Assert.Equal("carol", harness.Changelists.SubmittedCalls[^1].User);
        }
        finally
        {
            panel.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task Start_DefaultsTheUserFilterToTheConnectedUser()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var panel = harness.CreateSubmittedPanel(documents);
        try
        {
            await panel.StartAsync();

            Assert.Equal("bob", panel.UserFilterText);
            Assert.Equal("bob", harness.Changelists.SubmittedCalls[^1].User);
        }
        finally
        {
            panel.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task GoToChange_InvalidNumberShowsAnError_ValidNumberOpensTheDocument()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var panel = harness.CreateSubmittedPanel(documents);
        try
        {
            panel.GoToChangeText = "abc";
            panel.GoToChangeCommand.Execute(null);
            Assert.NotNull(panel.ErrorMessage);
            Assert.Empty(documents.Documents);

            panel.GoToChangeText = "123";
            panel.GoToChangeCommand.Execute(null);

            var document = Assert.IsType<SubmittedChangelistDocumentViewModel>(Assert.Single(documents.Documents));
            Assert.Equal("cl:123", document.Key);
        }
        finally
        {
            panel.Dispose();
            documents.Dispose();
        }
    }

    private static ChangelistSummary Summary(int number) =>
        new(number, "bob", "bob-dev", DateTimeOffset.UnixEpoch, $"Change {number}", ChangelistStatus.Submitted, false);
}
