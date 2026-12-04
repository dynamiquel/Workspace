using Microsoft.Extensions.Logging;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Shell;

/// <summary>
/// Get Latest: resolves the head change of the workspace view and syncs the whole workspace to it.
/// Shared by the top bar and the status bar.
/// </summary>
public sealed partial class SyncActions(
    SessionViewModel session,
    ISyncService sync,
    IOperationQueue queue,
    IDialogService dialogs,
    IToastService toasts,
    ILogger<SyncActions> logger)
{
    public async Task<bool> GetLatestAsync(CancellationToken ct = default)
    {
        if (!session.IsReady || session.Context is not { Client: { } client } ctx)
        {
            return false;
        }

        try
        {
            var head = await queue.RunAsync("Finding the head changelist", OperationLane.Read,
                op => sync.GetHeadChangeAsync(ctx, op.CancellationToken), ct);
            if (head <= 0)
            {
                await dialogs.ShowErrorAsync("Get Latest", "The workspace has no submitted changelists to sync to.");
                return false;
            }

            try
            {
                await queue.RunAsync($"Syncing {client} to @{head}", OperationLane.Background,
                    op =>
                    {
                        // p4 can spend a long time building the file list before the first tagged record arrives.
                        op.Progress.Report(new OperationProgress(null, "Waiting for the server file list..."));
                        return sync.SyncWorkspaceAsync(ctx, head, new ProgressAdapter(op.Progress), op.CancellationToken);
                    },
                    ct, showInUi: true);
            }
            catch (WritableFilesException writable)
            {
                if (!await ConfirmForceSyncAsync(writable))
                {
                    return false;
                }

                await queue.RunAsync($"Force syncing {writable.LocalPaths.Count} writable files", OperationLane.Background,
                    op => sync.ForceSyncWritableFilesAsync(
                        ctx, head, writable.LocalPaths, new ProgressAdapter(op.Progress), op.CancellationToken),
                    ct, showInUi: true);
            }

            toasts.Show($"Synced @{head}", ToastKind.Success);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            Log.SyncFailed(logger, e);
            await dialogs.ShowErrorAsync("Get Latest", e.Message);
            return false;
        }
    }

    private async Task<bool> ConfirmForceSyncAsync(WritableFilesException writable)
    {
        const int PreviewCount = 10;
        var preview = string.Join(Environment.NewLine, writable.LocalPaths.Take(PreviewCount));
        var more = writable.LocalPaths.Count > PreviewCount
            ? $"{Environment.NewLine}... and {writable.LocalPaths.Count - PreviewCount} more"
            : "";
        var message =
            $"p4 did not update {writable.LocalPaths.Count} writable " +
            $"{(writable.LocalPaths.Count == 1 ? "file" : "files")} because they may contain edits:" +
            $"{Environment.NewLine}{Environment.NewLine}{preview}{more}" +
            $"{Environment.NewLine}{Environment.NewLine}Overwrite them and finish Get Latest?";
        return await dialogs.ConfirmAsync("Get Latest", message, "Force Sync", destructive: true);
    }

    private sealed class ProgressAdapter(IProgress<OperationProgress> progress) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value)
        {
            var bytesTotal = value.BytesTotal;
            var filesTotal = value.FilesTotal;
            var fraction = bytesTotal is > 0
                ? (double)value.BytesDone / bytesTotal.Value
                : filesTotal is > 0
                    ? (double)value.FilesDone / filesTotal.Value
                    : (double?)null;
            progress.Report(new OperationProgress(
                fraction is { } number ? Math.Clamp(number, 0, 1) : null,
                value.CurrentFile ?? $"{value.FilesDone} files"));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Get Latest failed")]
        public static partial void SyncFailed(ILogger logger, Exception exception);
    }
}
