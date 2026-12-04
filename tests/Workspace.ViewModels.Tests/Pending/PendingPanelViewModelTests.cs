using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Pending;

public sealed class PendingPanelViewModelTests
{
    [Fact]
    public async Task Refresh_UpdatesCardsInPlace()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.PendingResult = [Pending(9, "First description", opened: 2, shelved: 1)];
        using var panel = harness.CreatePendingPanel();

        await panel.RefreshAsync(TestContext.Current.CancellationToken);
        var card = Assert.Single(panel.Cards);
        Assert.Equal("First description", card.Description);

        harness.Changelists.PendingResult = [Pending(9, "Second description", opened: 3, shelved: 0)];
        await panel.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Same(card, Assert.Single(panel.Cards));
        Assert.Equal("Second description", card.Description);
        Assert.Equal("bob - 3 files", card.UserLine);
        Assert.False(card.HasShelf);
        Assert.All(harness.Changelists.PendingCalls, call => Assert.False(call.AllMyClients));
    }

    [Fact]
    public async Task Refresh_WhileOneRuns_SkipsTheSecond()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        harness.Changelists.Pending = async (_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return [];
        };
        using var panel = harness.CreatePendingPanel();

        var first = panel.RefreshAsync(TestContext.Current.CancellationToken);
        var second = panel.RefreshAsync(TestContext.Current.CancellationToken);
        await Wait.UntilAsync(() => Volatile.Read(ref calls) > 0);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, Volatile.Read(ref calls));

        gate.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task OpeningPendingDocument_SelectsItsCardWhenTheListLoads()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.PendingResult = [Pending(9, "First", 1, 0), Pending(10, "Second", 2, 0)];
        using var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        using var panel = harness.CreatePendingPanel(documents);

        var document = harness.CreateDocumentFactory(documents).CreatePendingChangelist(Pending(10, "Second", 2, 0));
        documents.Open(document, pin: true);
        await panel.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Same(panel.Cards.Single(card => card.Number == 10), panel.SelectedCard);
    }

    [Fact]
    public async Task NewChangelist_PromptsAndCreates()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        using var panel = harness.CreatePendingPanel();
        harness.Dialogs.PromptText = "New work";

        await panel.NewChangelistCommand.ExecuteAsync(null);

        Assert.Equal(["New work"], harness.Changelists.CreatedDescriptions);
        Assert.Contains(harness.Dialogs.Prompts, prompt => prompt.Multiline);
    }

    [Fact]
    public async Task MoveFiles_CallsReopenForTheTargetChange()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.PendingResult = [Pending(9, "Target", 1, 0)];
        using var panel = harness.CreatePendingPanel();
        await panel.RefreshAsync(TestContext.Current.CancellationToken);
        var card = Assert.Single(panel.Cards);

        await panel.MoveFilesAsync(card, ["//demo/Dev/Source/A.cpp"]);

        var call = Assert.Single(harness.Changelists.ReopenCalls);
        Assert.Equal(9, call.Into);
        Assert.Equal(["//demo/Dev/Source/A.cpp"], call.Paths);
    }

    [Fact]
    public async Task CardMenu_ExtensionTools_AreNestedUnderTheExtension()
    {
        using var harness = new SessionHarness();
        var folder = Directory.CreateDirectory(Path.Combine(harness.Paths.ExtensionsDirectory, "ue"));
        File.WriteAllText(Path.Combine(folder.FullName, "extension.json"), """
            { "id": "ue", "name": "UE Toolbox", "tools": [
              { "id": "convert", "label": "Convert to Edit", "exe": "x", "contexts": ["changelist"] } ] }
            """);
        var tools = harness.CreateTools();
        await tools.LoadAsync();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.PendingResult = [Pending(9, "Work", 1, 0)];
        using var panel = harness.CreatePendingPanel(tools: tools);
        await panel.RefreshAsync(TestContext.Current.CancellationToken);

        var menu = panel.BuildCardMenu(Assert.Single(panel.Cards));

        var group = Assert.Single(menu, item => item.Header == "UE Toolbox");
        Assert.True(group.HasChildren);
        Assert.Equal("Convert to Edit", Assert.Single(group.Children).Header);
    }

    [Fact]
    public async Task Refresh_Error_IsShownUntilTheNextSuccess()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.Pending = (_, _, _) => throw new InvalidOperationException("Server went away");
        using var panel = harness.CreatePendingPanel();

        await panel.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Server went away", panel.ErrorMessage);
        Assert.True(panel.HasError);

        harness.Changelists.Pending = (_, _, _) => Task.FromResult<IReadOnlyList<PendingChangelist>>([Pending(9, "Back", 1, 0)]);
        await panel.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(panel.ErrorMessage);
        Assert.Single(panel.Cards);
    }

    private static PendingChangelist Pending(int number, string description, int opened, int shelved) => new(
        new ChangelistSummary(number, "bob", "bob-dev", DateTimeOffset.UnixEpoch, description,
                              ChangelistStatus.Pending, shelved > 0),
        opened,
        shelved,
        AnyNeedsResolve: false,
        AnyOutdated: false);
}
