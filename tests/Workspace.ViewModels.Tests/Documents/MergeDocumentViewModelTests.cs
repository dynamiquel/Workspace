using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Text;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class MergeDocumentViewModelTests
{
    [Fact]
    public async Task Load_Conflict_ShowsBaseUntilResolvedAndChoicesRebuildTheResult()
    {
        using var harness = await ReadyAsync();
        harness.Resolve.Inputs = Inputs("a\nb\nc\n", "a\nX\nc\n", "a\nY\nc\n");
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            Assert.False(document.HasError);
            var conflict = Assert.Single(document.Conflicts);
            Assert.Equal("a\nb\nc\n", document.ResultText);
            Assert.Equal(MergeDecision.Undecided, conflict.Decision);
            Assert.Equal("1 of 1 conflicts remaining", document.ConflictSummary);
            Assert.Equal("a\nX\nc\n", document.TheirsText);
            Assert.Equal("a\nY\nc\n", document.YoursText);
            Assert.False(document.AcceptCommand.CanExecute(null));
            Assert.False(document.HasUnsavedChanges);

            conflict.TakeYoursCommand.Execute(null);

            Assert.Equal("a\nY\nc\n", document.ResultText);
            Assert.Equal(MergeDecision.Yours, conflict.Decision);
            Assert.Equal("Conflict resolved", document.ConflictSummary);
            Assert.True(document.AcceptCommand.CanExecute(null));
            Assert.True(document.HasUnsavedChanges);

            await document.AcceptCommand.ExecuteAsync(null);

            var accepted = Assert.Single(harness.Resolve.AcceptedMerges);
            Assert.Equal("//demo/Dev/Source/A.cpp", accepted.DepotPath);
            Assert.Equal("/ws/Source/A.cpp", accepted.LocalPath);
            Assert.Equal("a\nY\nc\n", Encoding.UTF8.GetString(accepted.Bytes));
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public void Toggles_CombineInTheOrderChecked()
    {
        using var harness = new SessionHarness();
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            document.SetMerge(Decode("a\nb\nc\n"), Decode("a\nX\nc\n"), Decode("a\nY\nc\n"), "theirs#2", "base#1");
            var conflict = Assert.Single(document.Conflicts);

            conflict.ToggleYoursCommand.Execute(null);
            conflict.ToggleTheirsCommand.Execute(null);
            Assert.Equal("a\nY\nX\nc\n", document.ResultText);
            Assert.Equal("Accepted current + incoming", conflict.StatusText);

            conflict.TakeBothCommand.Execute(null);
            Assert.Equal("a\nX\nY\nc\n", document.ResultText);

            conflict.ToggleTheirsCommand.Execute(null);
            Assert.Equal("a\nY\nc\n", document.ResultText);

            conflict.ResetCommand.Execute(null);
            Assert.Equal("a\nb\nc\n", document.ResultText);
            Assert.True(conflict.IsUndecided);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public void ApplyResultEdit_MarksOnlyTheEditedChangeAsManual()
    {
        using var harness = new SessionHarness();
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            document.SetMerge(
                Decode("a\nb\nc\nd\ne\n"), Decode("a\nX\nc\nd\nE\n"), Decode("a\nY\nc\nd\ne\n"), "theirs#2", "base#1");
            var conflict = Assert.Single(document.Conflicts);
            var incoming = Assert.Single(document.Changes, change => !change.IsConflict);
            Assert.Equal("a\nb\nc\nd\nE\n", document.ResultText);

            var starts = document.ResultChunkStarts.ToArray();
            document.ApplyResultEdit("a\nhand written\nc\nd\nE\n", starts);

            Assert.Equal(MergeDecision.Manual, conflict.Decision);
            Assert.False(document.HasUnresolvedConflicts);
            Assert.Equal(MergeDecision.Theirs, incoming.Decision);

            incoming.ToggleTheirsCommand.Execute(null);
            Assert.Equal("a\nhand written\nc\nd\ne\n", document.ResultText);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public void AcceptAll_ResolvesEveryConflictAndAlignsThePanes()
    {
        using var harness = new SessionHarness();
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            document.SetMerge(
                Decode("1\n2\n3\n4\n5\n"), Decode("1\nT\nT2\n3\n4\nT5\n"), Decode("1\nY\n3\n4\nY5\n"), "theirs#2", "base#1");
            Assert.Equal(2, document.Conflicts.Count);

            document.AcceptAllTheirsCommand.Execute(null);
            Assert.Equal("1\nT\nT2\n3\n4\nT5\n", document.ResultText);
            Assert.False(document.HasUnresolvedConflicts);

            document.AcceptAllYoursCommand.Execute(null);
            Assert.Equal("1\nY\n3\n4\nY5\n", document.ResultText);

            var presentation = document.Presentation;
            Assert.Equal(presentation.Theirs.Layout.TotalRows, presentation.Yours.Layout.TotalRows);
            var block = presentation.TopBlocks[document.Conflicts[0].ChunkIndex];
            Assert.Equal(3, block.Count);
            Assert.Equal(presentation.Theirs.Layout.TextRow(3), presentation.Yours.Layout.TextRow(2));
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public void NextConflict_CyclesAndRequestsReveal()
    {
        using var harness = new SessionHarness();
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            document.SetMerge(
                Decode("1\n2\n3\n4\n5\n"), Decode("1\nT\n3\n4\nT5\n"), Decode("1\nY\n3\n4\nY5\n"), "theirs#2", "base#1");
            var revealed = new List<int>();
            document.ChunkRevealRequested += (_, index) => revealed.Add(index);

            Assert.Equal(document.Conflicts[0].ChunkIndex, document.CurrentChunkIndex);
            document.NextConflictCommand.Execute(null);
            document.NextConflictCommand.Execute(null);
            document.PreviousConflictCommand.Execute(null);

            Assert.Equal(
                [document.Conflicts[1].ChunkIndex, document.Conflicts[0].ChunkIndex, document.Conflicts[1].ChunkIndex],
                revealed);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task Load_NonOverlappingChanges_MergesWithoutConflicts()
    {
        using var harness = await ReadyAsync();
        harness.Resolve.Inputs = Inputs("a\nb\nc\n", "a\nB\nc\n", "a\nb\nC\n");
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            Assert.Empty(document.Conflicts);
            Assert.Equal("a\nB\nC\n", document.ResultText);
            Assert.True(document.AcceptCommand.CanExecute(null));
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    [Fact]
    public async Task Load_BinaryFile_DoesNotOfferAManualMerge()
    {
        using var harness = await ReadyAsync();
        var inputs = Inputs("text\n", "text\n", "text\n") with { Yours = [0x00, 0x01, 0x02] };
        harness.Resolve.Inputs = inputs;
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = CreateMerge(harness, documents);
        try
        {
            await document.LoadAsync(TestContext.Current.CancellationToken);

            Assert.NotNull(document.ErrorMessage);
            Assert.Contains("Binary", document.ErrorMessage, StringComparison.Ordinal);
            Assert.Empty(document.Conflicts);
        }
        finally
        {
            document.Dispose();
            documents.Dispose();
        }
    }

    private static DecodedText Decode(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));

    private static async Task<SessionHarness> ReadyAsync()
    {
        var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        return harness;
    }

    private static MergeInputs Inputs(string @base, string theirs, string yours) => new(
        "//demo/Dev/Source/A.cpp", "/ws/Source/A.cpp",
        Encoding.UTF8.GetBytes(@base), Encoding.UTF8.GetBytes(theirs), Encoding.UTF8.GetBytes(yours),
        "//demo/Dev/Source/A.cpp#2", "//demo/Dev/Source/A.cpp#1");

    private static MergeDocumentViewModel CreateMerge(SessionHarness harness, DocumentsViewModel documents)
    {
        var row = new ChangelistFileRowViewModel(
            new FileState("//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
                1, 2, "edit", "text", 5, "edit", 9, "text", true, false, false, [], null),
            changelistHasShelf: false, fileIsShelved: false);
        return harness.CreateDocumentFactory(documents).CreateMerge(row);
    }
}
