using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Pending;

public sealed class ChangelistActionsTests
{
    private static readonly FileState Opened = new(
        "//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
        HaveRev: 1, HeadRev: 1, HeadAction: "edit", HeadType: "text", HeadChange: 1,
        OpenAction: "edit", OpenChange: 9, OpenType: "text",
        NeedsResolve: false, OurLock: false, LockedByOther: false, OtherOpenedBy: [], MovedFrom: null);

    [Fact]
    public async Task Submit_NumberedChange_SavesEditedDescriptionAndSubmits()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        harness.Dialogs.Respond = dialog =>
            dialog is SubmitDialogViewModel submit ? new SubmitRequest(submit.Description + " updated") : null;
        var actions = harness.CreateActions();

        var changed = await actions.SubmitAsync(9, TestContext.Current.CancellationToken);

        Assert.True(changed);
        Assert.Equal((9, "Description updated"), Assert.Single(harness.Changelists.SetDescriptions));
        Assert.Equal(9, Assert.Single(harness.Changelists.SubmitCalls));
    }

    [Fact]
    public async Task Submit_Cancelled_DoesNothing()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        harness.Dialogs.Respond = _ => null;
        var actions = harness.CreateActions();

        Assert.False(await actions.SubmitAsync(9, TestContext.Current.CancellationToken));
        Assert.Empty(harness.Changelists.SubmitCalls);
        Assert.Empty(harness.Changelists.SetDescriptions);
    }

    [Fact]
    public async Task Submit_DefaultChange_CreatesAndMovesFilesBeforeSubmitting()
    {
        using var harness = await ReadyAsync(0, [Opened]);
        harness.Dialogs.Respond = dialog =>
            dialog is SubmitDialogViewModel ? new SubmitRequest("Default work") : null;
        var actions = harness.CreateActions();

        Assert.True(await actions.SubmitAsync(0, TestContext.Current.CancellationToken));

        Assert.Equal(["Default work"], harness.Changelists.CreatedDescriptions);
        var reopen = Assert.Single(harness.Changelists.ReopenCalls);
        Assert.Equal(101, reopen.Into);
        Assert.Equal(["//demo/Dev/Source/A.cpp"], reopen.Paths);
        Assert.Equal(101, Assert.Single(harness.Changelists.SubmitCalls));
    }

    [Fact]
    public async Task Submit_ShelvedFiles_OffersToDeleteTheShelfAndRetries()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        harness.Dialogs.Respond = dialog =>
            dialog is SubmitDialogViewModel ? new SubmitRequest("Description") : null;
        harness.Changelists.SubmitFailures.Enqueue(new ShelvedFilesExistException(9));
        var actions = harness.CreateActions();

        Assert.True(await actions.SubmitAsync(9, TestContext.Current.CancellationToken));

        Assert.Equal([9, 9], harness.Changelists.SubmitCalls);
        var deleted = Assert.Single(harness.Changelists.DeletedShelves);
        Assert.Equal(9, deleted.Change);
        Assert.Single(harness.Dialogs.Confirmations);
    }

    [Fact]
    public async Task Submit_UnresolvedFiles_ShowsThemWithoutCallingSubmit()
    {
        using var harness = await ReadyAsync(9, [Opened with { NeedsResolve = true }]);
        var actions = harness.CreateActions();

        Assert.False(await actions.SubmitAsync(9, TestContext.Current.CancellationToken));

        Assert.Contains("//demo/Dev/Source/A.cpp", Assert.Single(harness.Dialogs.Errors).Message);
        Assert.Empty(harness.Changelists.SubmitCalls);
    }

    [Fact]
    public async Task Delete_NonEmptyChangelist_IsRefused()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        var actions = harness.CreateActions();

        Assert.False(await actions.DeleteAsync(9, TestContext.Current.CancellationToken));

        Assert.Empty(harness.Changelists.DeleteCalls);
        Assert.Single(harness.Dialogs.Errors);
    }

    [Fact]
    public async Task Delete_EmptyChangelist_ConfirmsAndDeletes()
    {
        using var harness = await ReadyAsync(9, []);
        var actions = harness.CreateActions();

        Assert.True(await actions.DeleteAsync(9, TestContext.Current.CancellationToken));

        Assert.Equal(9, Assert.Single(harness.Changelists.DeleteCalls));
    }

    [Fact]
    public async Task Delete_ChangelistWithOnlyAShelf_WarnsAndDeletesShelfThenChangelist()
    {
        var shelved = new ShelvedFile("//demo/Dev/Source/A.cpp", "edit", "text", null, 1);
        using var harness = await ReadyAsync(9, [], [shelved]);
        var actions = harness.CreateActions();

        Assert.True(await actions.DeleteAsync(9, TestContext.Current.CancellationToken));

        var warning = Assert.Single(harness.Dialogs.Confirmations);
        Assert.Contains("shelved file", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((9, (IReadOnlyList<string>?)null), Assert.Single(harness.Changelists.DeletedShelves));
        Assert.Equal(9, Assert.Single(harness.Changelists.DeleteCalls));
    }

    [Fact]
    public async Task EditDescription_SavesTheDialogValue()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        harness.Dialogs.Respond = dialog =>
            dialog is EditDescriptionDialogViewModel ? "Better description" : null;
        var actions = harness.CreateActions();

        Assert.True(await actions.EditDescriptionAsync(9, "Description", TestContext.Current.CancellationToken));

        Assert.Equal((9, "Better description"), Assert.Single(harness.Changelists.SetDescriptions));
    }

    [Fact]
    public async Task RevertAndShelve_PassTheSelectedPathsAndFlags()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        var actions = harness.CreateActions();
        string[] paths = ["//demo/Dev/Source/A.cpp"];

        Assert.True(await actions.RevertFilesAsync(9, paths, unchangedOnly: true, TestContext.Current.CancellationToken));
        Assert.True(await actions.ShelveFilesAsync(9, paths, TestContext.Current.CancellationToken));
        Assert.True(await actions.DeleteFilesFromShelfAsync(9, paths, TestContext.Current.CancellationToken));

        Assert.Equal((9, paths, true), Assert.Single(harness.Changelists.Reverts));
        Assert.Equal((9, paths), Assert.Single(harness.Changelists.Shelves));
        Assert.Equal((9, paths), Assert.Single(harness.Changelists.DeletedShelves));
    }

    [Fact]
    public async Task ResolveAsync_PassesTheSelectionAndReportsConflicts()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        harness.Resolve.Unresolved = ["//demo/Dev/Source/A.cpp"];
        var actions = harness.CreateActions();
        string[] paths = ["//demo/Dev/Source/A.cpp"];

        Assert.True(await actions.ResolveAsync(9, paths, TestContext.Current.CancellationToken));

        Assert.Equal((9, (IReadOnlyList<string>?)paths), Assert.Single(harness.Resolve.AutoResolveCalls));
        var toast = Assert.Single(harness.Toasts.Items);
        Assert.Contains("conflicts", toast.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ToastKind.Warning, toast.Kind);
    }

    [Fact]
    public async Task AcceptTheirsAndYours_PassTheSelectedPaths()
    {
        using var harness = await ReadyAsync(9, [Opened]);
        var actions = harness.CreateActions();
        string[] paths = ["//demo/Dev/Source/A.cpp"];

        Assert.True(await actions.AcceptTheirsAsync(paths, TestContext.Current.CancellationToken));
        Assert.True(await actions.AcceptYoursAsync(paths, TestContext.Current.CancellationToken));

        Assert.Equal(paths, Assert.Single(harness.Resolve.AcceptTheirsCalls));
        Assert.Equal(paths, Assert.Single(harness.Resolve.AcceptYoursCalls));
    }

    private static async Task<SessionHarness> ReadyAsync(
        int change, IReadOnlyList<FileState> opened, IReadOnlyList<ShelvedFile>? shelved = null)
    {
        var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        shelved ??= [];
        var summary = new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Description",
                                            ChangelistStatus.Pending, shelved.Count > 0);
        harness.Changelists.PendingFiles = (_, _, _) =>
            Task.FromResult(new ChangelistFiles(summary, opened, shelved));
        return harness;
    }
}
