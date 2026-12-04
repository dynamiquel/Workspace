using Microsoft.Extensions.Logging.Abstractions;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class DocumentsViewModelTests
{
    private readonly DocumentsViewModel _documents = new(NullLogger<DocumentsViewModel>.Instance);

    [Fact]
    public void Open_Preview_ReplacesPreviousPreviewInPlace()
    {
        var pinned = Open("cl:1", pin: true);
        var first = Open("file://a", pin: false);
        var second = Open("file://b", pin: false);

        Assert.Equal<IDocumentViewModel>([pinned, second], _documents.Documents);
        Assert.Same(second, _documents.Active);
        Assert.True(second.IsPreview);
        Assert.True(first.IsDisposed);
        Assert.True(first.LoadToken.IsCancellationRequested);
        Assert.False(pinned.IsDisposed);
    }

    [Fact]
    public void Open_Pinned_KeepsPreviewAndInsertsAfterActive()
    {
        var preview = Open("file://a", pin: false);
        var pinned = Open("file://b", pin: true);
        _documents.Active = preview;
        var next = Open("file://c", pin: true);

        Assert.Equal<IDocumentViewModel>([preview, next, pinned], _documents.Documents);
        Assert.True(preview.IsPreview);
        Assert.False(pinned.IsPreview);
        Assert.False(preview.IsDisposed);
    }

    [Fact]
    public void Pin_PreviewTab_SurvivesNextPreviewOpen()
    {
        var first = Open("file://a", pin: false);
        _documents.PinCommand.Execute(first);
        var second = Open("file://b", pin: false);

        Assert.Equal<IDocumentViewModel>([first, second], _documents.Documents);
        Assert.False(first.IsPreview);
        Assert.Same(second, _documents.Preview);
    }

    [Fact]
    public void Open_SameKey_ActivatesExistingAndDisposesDuplicate()
    {
        var original = Open("file://a", pin: true);
        Open("file://b", pin: true);
        var duplicate = new FakeDocument("file://a");

        var shown = _documents.Open(duplicate, pin: false);

        Assert.Same(original, shown);
        Assert.Same(original, _documents.Active);
        Assert.Equal(2, _documents.Documents.Count);
        Assert.True(duplicate.IsDisposed);
        Assert.Equal(0, duplicate.Loads);
        Assert.Equal(1, original.Loads);
        Assert.False(original.IsPreview);
    }

    [Fact]
    public void Open_SameKeyPinned_PinsExistingPreview()
    {
        var preview = Open("file://a", pin: false);

        _documents.Open(new FakeDocument("file://a"), pin: true);

        Assert.False(preview.IsPreview);
        Assert.Single(_documents.Documents);
    }

    [Fact]
    public void Close_CancelsLoadDisposesAndActivatesNeighbour()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: true);
        var c = Open("file://c", pin: true);
        _documents.Active = b;

        _documents.CloseCommand.Execute(b);

        Assert.Equal<IDocumentViewModel>([a, c], _documents.Documents);
        Assert.Same(c, _documents.Active);
        Assert.True(b.IsDisposed);
        Assert.True(b.LoadToken.IsCancellationRequested);
        Assert.False(a.LoadToken.IsCancellationRequested);
    }

    [Fact]
    public void Close_InactiveTab_KeepsActive()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: true);

        _documents.Close(a);

        Assert.Same(b, _documents.Active);
        Assert.True(a.IsDisposed);
    }

    [Fact]
    public void CloseActive_LastTab_LeavesNoActiveDocument()
    {
        var a = Open("file://a", pin: false);
        var changes = new List<string?>();
        _documents.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        _documents.CloseActiveCommand.Execute(null);

        Assert.Empty(_documents.Documents);
        Assert.Null(_documents.Active);
        Assert.False(_documents.HasDocuments);
        Assert.Contains(nameof(DocumentsViewModel.HasDocuments), changes);
        Assert.True(a.IsDisposed);
    }

    [Fact]
    public void CloseAll_ClosesEveryTab()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: false);

        _documents.CloseAll();

        Assert.Empty(_documents.Documents);
        Assert.True(a.IsDisposed && b.IsDisposed);
    }

    [Fact]
    public void CloseOthers_KeepsOnlyTheTargetTab()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: true);
        var c = Open("file://c", pin: true);

        _documents.CloseOthers(b);

        Assert.Same(b, Assert.Single(_documents.Documents));
        Assert.True(a.IsDisposed && c.IsDisposed);
        Assert.Same(b, _documents.Active);
    }

    [Fact]
    public void CloseToLeftAndRight_CloseOnlyTheRequestedSide()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: true);
        var c = Open("file://c", pin: true);
        var d = Open("file://d", pin: true);

        _documents.CloseToLeft(c);
        Assert.Equal<IDocumentViewModel>([c, d], _documents.Documents);
        Assert.True(a.IsDisposed && b.IsDisposed);

        _documents.CloseToRight(c);
        Assert.Same(c, Assert.Single(_documents.Documents));
        Assert.True(d.IsDisposed);
    }

    [Fact]
    public async Task RefreshActive_RefreshesOnlyTheActiveTab()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: true);

        await _documents.RefreshActiveAsync();

        Assert.Equal(0, a.Refreshes);
        Assert.Equal(1, b.Refreshes);
    }

    [Fact]
    public void Dispose_ReleasesEveryTab()
    {
        var a = Open("file://a", pin: true);
        var b = Open("file://b", pin: false);

        _documents.Dispose();

        Assert.Empty(_documents.Documents);
        Assert.True(a.IsDisposed && b.IsDisposed);
        Assert.True(a.LoadToken.IsCancellationRequested && b.LoadToken.IsCancellationRequested);
    }

    private FakeDocument Open(string key, bool pin)
    {
        var document = new FakeDocument(key);
        Assert.Same(document, _documents.Open(document, pin));
        return document;
    }
}
