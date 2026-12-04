using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Extensions;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Pending;

/// <summary>
/// The pending-changelist write actions shared by the panel cards and the CL document. Every
/// method reports its own errors and returns whether the caller should reload; confirmation happens here.
/// </summary>
public sealed partial class ChangelistActions(
    SessionViewModel session,
    IChangelistService changelists,
    IOperationQueue queue,
    IDialogService dialogs,
    IToastService toasts,
    ToolMenuBuilder tools,
    ActionOverrideRegistry overrides,
    IResolveService resolve,
    ILogger<ChangelistActions> logger)
{
    public Task<bool> EditDescriptionAsync(int change, string description, CancellationToken ct = default)
    {
        if (change == 0)
        {
            return Task.FromResult(false);
        }

        var dialog = new EditDescriptionDialogViewModel(change, description);
        return RunDialogAsync("Editing the description", async token =>
        {
            var updated = await dialogs.ShowAsync<string>(dialog);
            if (updated is null || updated == description || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync("Updating the changelist description", OperationLane.Write,
                async op => { await changelists.SetDescriptionAsync(ctx, change, updated, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show("Description updated", ToastKind.Success);
            return true;
        }, ct);
    }

    public Task<bool> RevertAsync(int change, bool unchangedOnly, CancellationToken ct = default) =>
        RunDialogAsync(unchangedOnly ? "Reverting unchanged files" : "Reverting files", async token =>
        {
            if (!await dialogs.ConfirmAsync(
                    unchangedOnly ? "Revert unchanged files" : "Revert all files",
                    unchangedOnly
                        ? "Revert every file in this changelist that has no content changes?"
                        : "Discard all changes in this changelist? This cannot be undone.",
                    unchangedOnly ? "Revert unchanged" : "Revert",
                    destructive: !unchangedOnly)
                || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync(unchangedOnly ? "Reverting unchanged files" : "Reverting files", OperationLane.Write,
                async op => { await changelists.RevertAsync(ctx, change, null, unchangedOnly, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show(unchangedOnly ? "Reverted unchanged files" : "Reverted files", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> ShelveAsync(int change, CancellationToken ct = default) =>
        RunDialogAsync("Shelving files", async token =>
        {
            if (change == 0 || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync("Shelving files", OperationLane.Write,
                async op => { await changelists.ShelveAsync(ctx, change, null, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show("Shelved the opened files", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> DeleteShelfAsync(int change, CancellationToken ct = default) =>
        RunDialogAsync("Deleting the shelf", async token =>
        {
            if (change == 0)
            {
                return false;
            }

            if (!await dialogs.ConfirmAsync("Delete shelf", "Delete every shelved file in this changelist?",
                    "Delete shelf", destructive: true)
                || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync("Deleting the shelf", OperationLane.Write,
                async op => { await changelists.DeleteShelfAsync(ctx, change, null, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show("Shelf deleted", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> UnshelveAsync(int intoChange, CancellationToken ct = default) =>
        RunDialogAsync("Unshelving files", async token =>
        {
            if (RequireContext() is not { } ctx)
            {
                return false;
            }

            var pending = await queue.RunAsync("Reading changelists", OperationLane.Read,
                op => changelists.GetPendingAsync(ctx, allMyClients: false, op.CancellationToken), token);
            var choices = pending
                .Where(item => item.ShelvedCount > 0 && item.Summary.Number != intoChange)
                .Select(item => item.Summary)
                .ToList();
            if (choices.Count == 0)
            {
                await dialogs.ShowErrorAsync("Unshelve", "No other changelist has shelved files.");
                return false;
            }

            var source = await dialogs.PickChangelistAsync("Unshelve from", choices, allowNew: false);
            if (source is not { } fromChange || fromChange == intoChange)
            {
                return false;
            }

            await queue.RunAsync($"Unshelving {fromChange}", OperationLane.Write,
                async op => { await changelists.UnshelveAsync(ctx, fromChange, intoChange, null, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show($"Unshelved {fromChange} into {NumberText(intoChange)}", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> DeleteAsync(int change, CancellationToken ct = default) =>
        RunDialogAsync("Deleting the changelist", async token =>
        {
            if (RequireContext() is not { } ctx)
            {
                return false;
            }

            var files = await queue.RunAsync("Reading the changelist", OperationLane.Read,
                op => changelists.GetPendingFilesAsync(ctx, change, op.CancellationToken), token);
            if (files.Opened.Count > 0)
            {
                await dialogs.ShowErrorAsync("Delete changelist",
                    "Revert the opened files before deleting this changelist.");
                return false;
            }

            var hasShelf = files.Shelved.Count > 0 || files.Summary.HasShelvedFiles;
            var shelfWarning = files.Shelved.Count > 0
                ? $" It has {files.Shelved.Count} shelved {(files.Shelved.Count == 1 ? "file" : "files")}, which will also be deleted."
                : " It has shelved files, which will also be deleted.";
            if (!await dialogs.ConfirmAsync("Delete changelist",
                    hasShelf
                        ? $"Delete changelist {NumberText(change)}?{shelfWarning}"
                        : $"Delete changelist {NumberText(change)}?",
                    "Delete", destructive: true))
            {
                return false;
            }

            await queue.RunAsync("Deleting the changelist", OperationLane.Write, async op =>
            {
                if (hasShelf)
                {
                    await changelists.DeleteShelfAsync(ctx, change, null, op.CancellationToken);
                }

                await changelists.DeleteAsync(ctx, change, op.CancellationToken);
                return true;
            }, token, showInUi: true);
            toasts.Show($"Deleted changelist {NumberText(change)}", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> MoveFilesAsync(int intoChange, IReadOnlyList<string> depotPaths, CancellationToken ct = default) =>
        RunDialogAsync("Moving files", async token =>
        {
            if (RequireContext() is not { } ctx || depotPaths.Count == 0)
            {
                return false;
            }

            var pending = await queue.RunAsync("Reading changelists", OperationLane.Read,
                op => changelists.GetPendingAsync(ctx, allMyClients: false, op.CancellationToken), token);
            var choices = pending
                .Where(item => item.Summary.Number != intoChange)
                .Select(item => item.Summary)
                .ToList();
            var target = await dialogs.PickChangelistAsync("Move to changelist", choices, allowNew: true);
            if (target is not { } targetChange)
            {
                return false;
            }

            if (targetChange == ChangelistPickerDialogViewModel.NewChange)
            {
                var description = await dialogs.PromptTextAsync("New changelist", "Description", multiline: true);
                if (description is null)
                {
                    return false;
                }

                targetChange = await queue.RunAsync("Creating a changelist", OperationLane.Write,
                    op => changelists.CreateAsync(ctx, description, op.CancellationToken), token, showInUi: true);
            }

            await queue.RunAsync($"Moving files to {NumberText(targetChange)}", OperationLane.Write,
                async op => { await changelists.ReopenAsync(ctx, targetChange, depotPaths, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show($"Moved {FilesText(depotPaths.Count)} to {NumberText(targetChange)}", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> RevertFilesAsync(
        int change, IReadOnlyList<string> depotPaths, bool unchangedOnly, CancellationToken ct = default) =>
        RunDialogAsync("Reverting files", async token =>
        {
            if (depotPaths.Count == 0)
            {
                return false;
            }

            if (!await dialogs.ConfirmAsync(unchangedOnly ? "Revert unchanged files" : "Revert files",
                    unchangedOnly
                        ? $"Revert the selected file(s) that have no content changes?"
                        : $"Discard the changes to {FilesText(depotPaths.Count)}? This cannot be undone.",
                    unchangedOnly ? "Revert unchanged" : "Revert", destructive: !unchangedOnly)
                || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync(unchangedOnly ? "Reverting unchanged files" : "Reverting files", OperationLane.Write,
                async op => { await changelists.RevertAsync(ctx, change, depotPaths, unchangedOnly, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show($"Reverted {FilesText(depotPaths.Count)}", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> ShelveFilesAsync(int change, IReadOnlyList<string> depotPaths, CancellationToken ct = default) =>
        RunDialogAsync("Shelving files", async token =>
        {
            if (change == 0 || depotPaths.Count == 0 || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync("Shelving files", OperationLane.Write,
                async op => { await changelists.ShelveAsync(ctx, change, depotPaths, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show($"Shelved {FilesText(depotPaths.Count)}", ToastKind.Success);
            return true;
        }, ct);

    public Task<bool> DeleteFilesFromShelfAsync(
        int change, IReadOnlyList<string> depotPaths, CancellationToken ct = default) =>
        RunDialogAsync("Deleting files from the shelf", async token =>
        {
            if (change == 0 || depotPaths.Count == 0)
            {
                return false;
            }

            if (!await dialogs.ConfirmAsync("Delete from shelf",
                    $"Remove {FilesText(depotPaths.Count)} from the shelf?", "Delete", destructive: true)
                || RequireContext() is not { } ctx)
            {
                return false;
            }

            await queue.RunAsync("Deleting files from the shelf", OperationLane.Write,
                async op => { await changelists.DeleteShelfAsync(ctx, change, depotPaths, op.CancellationToken); return true; },
                token, showInUi: true);
            toasts.Show("Removed from the shelf", ToastKind.Success);
            return true;
        }, ct);

    /// <summary>Auto resolve: clean merges are accepted; conflicting files stay unresolved.</summary>
    public Task<bool> ResolveAsync(int? change, IReadOnlyList<string>? paths, CancellationToken ct = default) =>
        RunDialogAsync("Resolving files", async token =>
        {
            if (RequireContext() is not { } ctx)
            {
                return false;
            }

            var remaining = await queue.RunAsync("Resolving files", OperationLane.Write,
                op => resolve.AutoResolveAsync(ctx, change, paths, op.CancellationToken), token, showInUi: true);
            if (remaining.Count == 0)
            {
                toasts.Show("Resolved all files", ToastKind.Success);
            }
            else
            {
                toasts.Show(
                    $"{remaining.Count} {(remaining.Count == 1 ? "file has" : "files have")} conflicts - use Merge manually",
                    ToastKind.Warning);
            }

            return true;
        }, ct);

    public Task<bool> AcceptTheirsAsync(IReadOnlyList<string> paths, CancellationToken ct = default) =>
        AcceptSideAsync(paths, theirs: true, ct);

    public Task<bool> AcceptYoursAsync(IReadOnlyList<string> paths, CancellationToken ct = default) =>
        AcceptSideAsync(paths, theirs: false, ct);

    private Task<bool> AcceptSideAsync(IReadOnlyList<string> paths, bool theirs, CancellationToken ct) =>
        RunDialogAsync(theirs ? "Accepting theirs" : "Accepting yours", async token =>
        {
            if (paths.Count == 0 || RequireContext() is not { } ctx)
            {
                return false;
            }

            var title = theirs ? "Accept theirs" : "Accept yours";
            if (!await dialogs.ConfirmAsync(title,
                    theirs
                        ? "Replace the working files with the depot revisions?"
                        : "Keep the working files and mark them resolved?",
                    title, destructive: theirs))
            {
                return false;
            }

            await queue.RunAsync(title, OperationLane.Write, async op =>
            {
                if (theirs)
                {
                    await resolve.AcceptTheirsAsync(ctx, paths, op.CancellationToken);
                }
                else
                {
                    await resolve.AcceptYoursAsync(ctx, paths, op.CancellationToken);
                }

                return true;
            }, token, showInUi: true);
            toasts.Show(theirs ? "Accepted theirs" : "Accepted yours", ToastKind.Success);
            return true;
        }, ct);

    /// <summary>
    /// Submit: an extension override wins; the default CL is first copied into a numbered CL.
    /// A shelf is offered for deletion, and unresolved files are reported before the server rejects them.
    /// </summary>
    public Task<bool> SubmitAsync(int change, CancellationToken ct = default) =>
        RunDialogAsync("Submitting", async token =>
        {
            if (RequireContext() is not { } ctx)
            {
                return false;
            }

            var files = await queue.RunAsync("Reading the changelist", OperationLane.Read,
                op => changelists.GetPendingFilesAsync(ctx, change, op.CancellationToken), token);
            if (files.Opened.Count == 0)
            {
                await dialogs.ShowErrorAsync("Submit", "This changelist has no opened files to submit.");
                return false;
            }

            if (files.Opened.Any(file => file.NeedsResolve))
            {
                await dialogs.ShowErrorAsync("Submit",
                    "These files still need resolve:\n" + string.Join('\n', files.Opened
                        .Where(file => file.NeedsResolve)
                        .Select(file => file.DepotPath)));
                return false;
            }

            var selection = tools.CreateSelection(
                change,
                [.. files.Opened.Select(file => file.DepotPath)],
                [.. files.Opened.Where(file => file.LocalPath is not null).Select(file => file.LocalPath!)]);
            if (selection is not null && overrides.TryGetOverride("changelist.submit", selection) is { } actionOverride)
            {
                await tools.RunAsync(actionOverride.Extension, actionOverride.Tool, selection);
                return false;
            }

            var dialog = new SubmitDialogViewModel(
                NumberText(change), files.Summary.Description,
                [.. files.Opened.Select(file => new SubmitFileRow(
                    file.DepotPath, file.OpenAction ?? "", file.NeedsResolve))]);
            var request = await dialogs.ShowAsync<SubmitRequest>(dialog);
            if (request is null)
            {
                return false;
            }

            var target = change;
            if (target == 0)
            {
                target = await queue.RunAsync("Creating a changelist", OperationLane.Write,
                    op => changelists.CreateAsync(ctx, request.Description, op.CancellationToken), token, showInUi: true);
                var paths = files.Opened.Select(file => file.DepotPath).ToList();
                await queue.RunAsync("Moving files to the new changelist", OperationLane.Write,
                    async op => { await changelists.ReopenAsync(ctx, target, paths, op.CancellationToken); return true; },
                    token, showInUi: true);
            }
            else if (!string.Equals(request.Description, files.Summary.Description, StringComparison.Ordinal))
            {
                await queue.RunAsync("Updating the changelist description", OperationLane.Write,
                    async op => { await changelists.SetDescriptionAsync(ctx, target, request.Description, op.CancellationToken); return true; },
                    token, showInUi: true);
            }

            try
            {
                await SubmitCoreAsync(ctx, target, token);
            }
            catch (ShelvedFilesExistException)
            {
                if (!await dialogs.ConfirmAsync("Changelist has a shelf",
                        "Delete the shelf and submit?", "Delete shelf and submit", destructive: true))
                {
                    return false;
                }

                await queue.RunAsync("Deleting the shelf", OperationLane.Write,
                    async op => { await changelists.DeleteShelfAsync(ctx, target, null, op.CancellationToken); return true; },
                    token, showInUi: true);
                await SubmitCoreAsync(ctx, target, token);
            }

            toasts.Show($"Submitted @{target}", ToastKind.Success);
            return true;
        }, ct);

    private async Task SubmitCoreAsync(P4Context ctx, int target, CancellationToken token)
    {
        await queue.RunAsync("Submitting", OperationLane.Write,
            async op => { await changelists.SubmitAsync(ctx, target, op.CancellationToken); return true; },
            token, showInUi: true);
    }

    private async Task<bool> RunDialogAsync(string title, Func<CancellationToken, Task<bool>> action, CancellationToken ct)
    {
        try
        {
            return await action(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            Log.ActionFailed(logger, title, e);
            await dialogs.ShowErrorAsync(title, e.Message);
            return false;
        }
    }

    private P4Context? RequireContext() => session.Context;

    private static string NumberText(int change) => change == 0 ? "default" : change.ToString();

    private static string FilesText(int count) => $"{count} {(count == 1 ? "file" : "files")}";

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Changelist action {Action} failed")]
        public static partial void ActionFailed(ILogger logger, string action, Exception exception);
    }
}
