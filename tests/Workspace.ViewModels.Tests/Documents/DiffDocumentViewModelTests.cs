using System.Text;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class DiffDocumentViewModelTests
{
    [Fact]
    public async Task RevertHunk_WritesTheRevertedBytesAndReloads()
    {
        using var harness = await ReadyAsync();
        var left = Encoding.UTF8.GetBytes("int a = 1;\nint b = 2;\nint c = 3;\n");
        var right = Encoding.UTF8.GetBytes("int a = 9;\nint b = 2;\nint c = 9;\n");
        harness.Content.Revision = (_, _, _) => Task.FromResult(left);
        harness.Content.Local = (_, _) => Task.FromResult(
            harness.Content.Writes.Count > 0 ? harness.Content.Writes[^1].Bytes : right);
        var document = CreateDocument(harness);
        await document.LoadAsync(TestContext.Current.CancellationToken);
        var hunk = document.Diff.Model!.Hunks[0];

        await document.RevertHunkAsync(hunk, TestContext.Current.CancellationToken);

        var written = Assert.Single(harness.Content.Writes);
        Assert.Equal("int a = 1;\nint b = 2;\nint c = 9;\n", Encoding.UTF8.GetString(written.Bytes));
        Assert.Single(document.Diff.Model!.Hunks);
        Assert.Empty(harness.Changelists.Reverts);
        document.Dispose();
    }

    [Fact]
    public async Task RevertHunk_FileChangedOnDisk_DoesNotWrite()
    {
        using var harness = await ReadyAsync();
        var left = Encoding.UTF8.GetBytes("int a = 1;\n");
        var right = Encoding.UTF8.GetBytes("int a = 9;\n");
        harness.Content.Revision = (_, _, _) => Task.FromResult(left);
        harness.Content.Local = (_, _) => Task.FromResult(right);
        var document = CreateDocument(harness);
        await document.LoadAsync(TestContext.Current.CancellationToken);
        var hunk = document.Diff.Model!.Hunks[0];

        var changed = Encoding.UTF8.GetBytes("int a = 8;\n");
        harness.Content.Local = (_, _) => Task.FromResult(changed);
        await document.RevertHunkAsync(hunk, TestContext.Current.CancellationToken);

        Assert.Empty(harness.Content.Writes);
        Assert.Contains("File changed on disk", Assert.Single(harness.Dialogs.Errors).Message);
        document.Dispose();
    }

    [Fact]
    public async Task ShelvedDiff_IsReadOnly()
    {
        using var harness = await ReadyAsync();
        harness.Content.Revision = (_, spec, _) => Task.FromResult(
            Encoding.UTF8.GetBytes(spec.Contains("@=", StringComparison.Ordinal) ? "int a = 2;\n" : "int a = 1;\n"));
        var row = new ChangelistFileRowViewModel(new ShelvedFile("//demo/Dev/Source/A.cpp", "edit", "text", null, 3));
        var document = harness.CreateDocumentFactory().CreateShelvedDiff(9, row);

        await document.LoadAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(document.Diff.Model);
        Assert.False(document.Diff.IsRightWritable);
        Assert.False(document.CanRevertFile);
        document.Dispose();
    }

    [Fact]
    public async Task OpenInDiffTool_OpenedFile_CopiesTheBaseAndOpensTheWorkingFileInPlace()
    {
        using var harness = await ReadyAsync();
        var left = Encoding.UTF8.GetBytes("int a = 1;\n");
        harness.Content.Revision = (_, _, _) => Task.FromResult(left);
        harness.Content.Local = (_, _) => Task.FromResult(Encoding.UTF8.GetBytes("int a = 2;\n"));
        var document = CreateDocument(harness);
        Assert.False(document.OpenInDiffToolCommand.CanExecute(null));

        harness.P4Options.CurrentValue.DiffToolCommand = "meld {left} {right}";
        await document.LoadAsync(TestContext.Current.CancellationToken);
        await document.OpenInDiffToolCommand.ExecuteAsync(null);

        var copy = Assert.Single(harness.Content.TempCopies);
        Assert.Equal(("A.cpp", left), copy);
        Assert.Equal(("/tmp/copy-1/A.cpp", "/ws/Source/A.cpp"), Assert.Single(harness.Platform.OpenedInDiffTool));
        document.Dispose();
    }

    [Fact]
    public async Task OpenInDiffTool_ShelvedFile_CopiesBothSides()
    {
        using var harness = await ReadyAsync();
        harness.P4Options.CurrentValue.DiffToolCommand = "meld {left} {right}";
        harness.Content.Revision = (_, spec, _) => Task.FromResult(
            Encoding.UTF8.GetBytes(spec.Contains("@=", StringComparison.Ordinal) ? "int a = 2;\n" : "int a = 1;\n"));
        var row = new ChangelistFileRowViewModel(new ShelvedFile("//demo/Dev/Source/A.cpp", "edit", "text", null, 3));
        var document = harness.CreateDocumentFactory().CreateShelvedDiff(9, row);
        await document.LoadAsync(TestContext.Current.CancellationToken);

        await document.OpenInDiffToolCommand.ExecuteAsync(null);

        Assert.Equal(["int a = 1;\n", "int a = 2;\n"], harness.Content.TempCopies.Select(c => Encoding.UTF8.GetString(c.Bytes)));
        Assert.Equal(("/tmp/copy-1/A.cpp", "/tmp/copy-2/A.cpp"), Assert.Single(harness.Platform.OpenedInDiffTool));
        document.Dispose();
    }

    private static async Task<SessionHarness> ReadyAsync()
    {
        var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        return harness;
    }

    private static DiffDocumentViewModel CreateDocument(SessionHarness harness)
    {
        var state = new FileState(
            "//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
            HaveRev: 1, HeadRev: 1, HeadAction: "edit", HeadType: "text", HeadChange: 1,
            OpenAction: "edit", OpenChange: 9, OpenType: "text",
            NeedsResolve: false, OurLock: false, LockedByOther: false, OtherOpenedBy: [], MovedFrom: null);
        var row = new ChangelistFileRowViewModel(state, changelistHasShelf: false, fileIsShelved: false);
        return harness.CreateDocumentFactory().CreateOpenedDiff(9, row);
    }
}
