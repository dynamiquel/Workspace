using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Submitted;

public sealed class SubmittedChangelistDocumentViewModelTests
{
    [Fact]
    public async Task Load_MapsTheHeaderAndReadOnlyFiles()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.SubmittedDetail = (_, change, _) => Task.FromResult(new SubmittedChangelist(
            new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Full description",
                                  ChangelistStatus.Submitted, false),
            [
                new SubmittedFile("//demo/Dev/Source/A.cpp", 3, "edit", "text", "ABC", 10),
                new SubmittedFile("//demo/Dev/Docs/new.txt", 1, "add", "text", null, 12),
                new SubmittedFile("//demo/Dev/Docs/old.txt", 2, "delete", "text", null, 4),
            ]));
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = harness.CreateDocumentFactory(documents).CreateSubmittedChangelist(123);
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            Assert.Equal("Change 123", document.Title);
            Assert.Equal("123", document.NumberText);
            Assert.Equal("Full description", document.Description);
            Assert.Equal("bob", document.UserText);
            Assert.Equal("bob-dev", document.ClientText);
            Assert.Equal(3, document.Files.Count);
            Assert.True(document.Files[0].IsEdit);
            Assert.True(document.Files[1].IsAdd);
            Assert.True(document.Files[2].IsDelete);
            Assert.Equal("#3", document.Files[0].RevText);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task OpenFile_RevisionActions_OpenTheExpectedDiffs()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Changelists.SubmittedDetail = (_, change, _) => Task.FromResult(new SubmittedChangelist(
            new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Submitted",
                                  ChangelistStatus.Submitted, false),
            [
                new SubmittedFile("//demo/Dev/Source/A.cpp", 3, "edit", "text", "ABC", 10),
                new SubmittedFile("//demo/Dev/Docs/new.txt", 1, "add", "text", null, 12),
            ]));
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = harness.CreateDocumentFactory(documents).CreateSubmittedChangelist(123);
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            document.OpenFile(document.Files[0], pin: false);
            document.OpenFile(document.Files[1], pin: true);

            Assert.Equal(2, documents.Documents.Count);
            Assert.StartsWith("diff:submitted://demo/Dev/Source/A.cpp#3", documents.Documents[0].Key, StringComparison.Ordinal);
            Assert.Contains("#3", documents.Documents[0].Title, StringComparison.Ordinal);
            Assert.StartsWith("diff:submitted://demo/Dev/Docs/new.txt#1", documents.Documents[1].Key, StringComparison.Ordinal);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }
}
