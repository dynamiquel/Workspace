using System.Text;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class FileDocumentViewModelTests : IDisposable
{
    private readonly SessionHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task SelectRevision_SecondClickWins_AndCancelsTheFirstLoad()
    {
        await ConnectAsync();
        var firstGate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Content.Revision = (_, spec, ct) => spec switch
        {
            var s when s.EndsWith("#head", StringComparison.Ordinal) => Task.FromResult(Encoding.UTF8.GetBytes("head\n")),
            var s when s.EndsWith("#2", StringComparison.Ordinal) => secondGate.Task.WaitAsync(ct),
            var s when s.EndsWith("#1", StringComparison.Ordinal) => firstGate.Task.WaitAsync(ct),
            _ => Task.FromResult(Array.Empty<byte>()),
        };
        var document = Document();
        await document.LoadAsync(TestContext.Current.CancellationToken);

        var first = document.SelectRevisionAsync(Row(3, 2));
        await Wait.UntilAsync(() => _harness.Content.RevisionCalls.Any(call => call.Spec.EndsWith("#2", StringComparison.Ordinal)));
        var firstToken = _harness.Content.RevisionCalls.First(call => call.Spec.EndsWith("#2", StringComparison.Ordinal)).Token;

        var second = document.SelectRevisionAsync(Row(2, 1));
        await Wait.UntilAsync(() => _harness.Content.RevisionCalls.Any(call => call.Spec.EndsWith("#1", StringComparison.Ordinal)));
        Assert.True(firstToken.IsCancellationRequested);

        firstGate.SetResult(Encoding.UTF8.GetBytes("int a = 1;\n"));
        await second;
        secondGate.SetResult(Encoding.UTF8.GetBytes("int a = 2;\n"));
        await first;

        Assert.Equal("int a = 1;", document.Code.Text);
        Assert.Equal("Revision #1", document.ContentLabel);
        Assert.Equal(1, document.SelectedRevision?.Rev);
    }

    [Fact]
    public async Task Load_WorkspaceView_ShowsTheLocalBytes()
    {
        await ConnectAsync();
        _harness.Content.Local = (_, _) => Task.FromResult(Encoding.UTF8.GetBytes("local text\n"));
        _harness.Content.Revision = (_, _, _) => Task.FromResult(Encoding.UTF8.GetBytes("head text\n"));
        var document = _harness.CreateDocumentFactory().CreateFile(
            "file://a", "A.cpp", "//c/A.cpp", "//d/A.cpp", "/ws/A.cpp", "text", fromWorkspace: true);

        await document.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("local text", document.Code.Text);
        Assert.Equal("Local file", document.ContentLabel);
        Assert.Empty(_harness.Content.RevisionCalls);
    }

    [Fact]
    public async Task Load_WorkspaceViewMissingLocalCopy_FallsBackToHead()
    {
        await ConnectAsync();
        _harness.Content.Local = (_, _) => throw new FileNotFoundException("gone");
        _harness.Content.Revision = (_, _, _) => Task.FromResult(Encoding.UTF8.GetBytes("head text\n"));
        var document = _harness.CreateDocumentFactory().CreateFile(
            "file://a", "A.cpp", "//c/A.cpp", "//d/A.cpp", "/ws/A.cpp", "text", fromWorkspace: true);

        await document.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("head text", document.Code.Text);
        Assert.Equal("Head revision", document.ContentLabel);
    }

    [Fact]
    public async Task Load_FileHistory_ShowsTheRevisionRows()
    {
        await ConnectAsync();
        _harness.History.FileHistory = (_, _, _, _, _) => Task.FromResult<IReadOnlyList<FileRevision>>(
        [
            new("//d/A.cpp", 2, 12, "edit", "text", DateTimeOffset.UnixEpoch, "bob", "bob-dev", "second", "D2", 10),
            new("//d/A.cpp", 1, 11, "add", "text", DateTimeOffset.UnixEpoch, "bob", "bob-dev", "first", "D1", 9),
        ]);
        _harness.Content.Revision = (_, _, _) => Task.FromResult(Encoding.UTF8.GetBytes("head\n"));
        var document = Document();

        await document.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal([2, 1], document.History.Rows.Select(row => row.Rev));
        Assert.Equal([12, 11], document.History.Rows.Select(row => row.Change));
    }

    private async Task ConnectAsync() =>
        await _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);

    private FileDocumentViewModel Document() =>
        _harness.CreateDocumentFactory().CreateFile(
            "file://a", "A.cpp", "//c/A.cpp", "//d/A.cpp", "/ws/A.cpp", "text", fromWorkspace: false);

    private static HistoryRow Row(int change, int rev) =>
        new(change, rev, DateTimeOffset.UnixEpoch, "bob", "edit", $"revision {rev}");
}
