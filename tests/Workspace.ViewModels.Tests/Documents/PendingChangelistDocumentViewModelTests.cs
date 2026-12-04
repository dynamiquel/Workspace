using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class PendingChangelistDocumentViewModelTests
{
    [Fact]
    public async Task Load_MapsOpenedAndShelvedSectionsAndBadges()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var summary = new ChangelistSummary(
            9, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Pending work", ChangelistStatus.Pending, true);
        var opened = new FileState(
            "//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
            HaveRev: 1, HeadRev: 2, HeadAction: "edit", HeadType: "text", HeadChange: 5,
            OpenAction: "edit", OpenChange: 9, OpenType: "text",
            NeedsResolve: true, OurLock: false, LockedByOther: true,
            OtherOpenedBy: ["other@other-dev"], MovedFrom: null);
        var shelved = new ShelvedFile("//demo/Dev/Source/B.h", "edit", "text", "ABC", 12);
        harness.Changelists.PendingFiles = (_, _, _) => Task.FromResult(new ChangelistFiles(summary, [opened], [shelved]));
        harness.ShelfMatches.Result = new Dictionary<string, ShelfMatch>
        {
            ["//demo/Dev/Source/B.h"] = ShelfMatch.Matches,
        };
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = harness.CreateDocumentFactory(documents).CreatePendingChangelist(
            new PendingChangelist(summary, 1, 1, true, true));
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            Assert.Equal("9", document.NumberText);
            Assert.Equal("Pending work", document.Description);
            Assert.True(document.HasOpenedFiles);
            Assert.True(document.HasShelvedFiles);
            Assert.Equal("Opened - 1", document.OpenedHeader);
            Assert.Equal("Shelved - 1", document.ShelvedHeader);

            var row = Assert.Single(document.OpenedRows);
            Assert.True(row.IsOutdated);
            Assert.True(row.NeedsResolve);
            Assert.True(row.LockedByOther);
            Assert.True(row.OpenedByOther);
            Assert.True(row.ShowNotShelved);
            Assert.Equal("A.cpp", row.FileName);

            var shelfRow = Assert.Single(document.ShelvedRows);
            await Wait.UntilAsync(() => shelfRow.Match != ShelfMatch.Checking);
            Assert.True(shelfRow.IsShelvedFile);
            Assert.Equal(ShelfMatch.Matches, shelfRow.Match);
            Assert.Equal("matches", shelfRow.MatchText);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task Load_OpenedFileThatIsShelved_ShowsTheMatchBadge()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var summary = new ChangelistSummary(9, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work",
                                            ChangelistStatus.Pending, true);
        var state = State("//demo/Dev/Source/A.cpp");
        harness.Changelists.PendingFiles = (_, _, _) => Task.FromResult(new ChangelistFiles(
            summary,
            [state],
            [new ShelvedFile(state.DepotPath, "edit", "text", "ABC", 12)]));
        harness.ShelfMatches.Result = new Dictionary<string, ShelfMatch> { [state.DepotPath] = ShelfMatch.Matches };
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = harness.CreateDocumentFactory(documents).CreatePendingChangelist(
            new PendingChangelist(summary, 1, 1, false, false));
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            var row = Assert.Single(document.OpenedRows);
            Assert.True(row.HasMatchBadge);
            await Wait.UntilAsync(() => row.Match == ShelfMatch.Matches);
            Assert.Equal("matches", row.MatchText);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task OpenFile_UsesADistinctDiffKeyForOpenedAndShelvedFiles()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var summary = new ChangelistSummary(9, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work",
                                            ChangelistStatus.Pending, true);
        harness.Changelists.PendingFiles = (_, _, _) => Task.FromResult(new ChangelistFiles(summary, [], []));
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = harness.CreateDocumentFactory(documents).CreatePendingChangelist(
            new PendingChangelist(summary, 0, 0, false, false));
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);
            var opened = new ChangelistFileRowViewModel(State("//demo/Dev/A.cpp"), changelistHasShelf: false, fileIsShelved: false);
            var shelved = new ChangelistFileRowViewModel(new ShelvedFile("//demo/Dev/A.cpp", "edit", "text", null, 1));

            document.OpenFile(opened, pin: false);
            document.OpenFile(shelved, pin: true);

            Assert.Equal(2, documents.Documents.Count);
            Assert.NotEqual(documents.Documents[0].Key, documents.Documents[1].Key);
            Assert.StartsWith("diff:opened:", documents.Documents[0].Key, StringComparison.Ordinal);
            Assert.StartsWith("diff:shelved:", documents.Documents[1].Key, StringComparison.Ordinal);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    private static FileState State(string depotPath) => new(
        depotPath, null, null, 1, 1, "edit", "text", 1, "edit", 9, "text",
        NeedsResolve: false, OurLock: false, LockedByOther: false, OtherOpenedBy: [], MovedFrom: null);
}
