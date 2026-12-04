using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>
/// File edits, adds, deletes, moves and path syncs. Every write publishes the scopes panels refresh on.
/// Callers run these on the Write lane (sync on Background), so the service only builds and runs one command.
/// </summary>
public sealed class FileActionsService(IP4Runner runner, IChangeNotifier notifier) : IFileActionsService
{
    public async Task EditAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct)
    {
        RequireAny(paths);
        await runner.RunAsync(ctx, P4Commands.Edit(change, paths), ct).ConfigureAwait(false);
        PublishFiles(paths);
    }

    public async Task AddAsync(P4Context ctx, int change, IReadOnlyList<string> localPaths, CancellationToken ct)
    {
        RequireAny(localPaths);
        // add takes local paths; escaping keeps a literal @ # % * from being read as a wildcard.
        var escaped = localPaths.Select(P4Path.EscapeForArg).ToList();
        await runner.RunAsync(ctx, P4Commands.Add(change, escaped), ct).ConfigureAwait(false);
        notifier.Publish(new ChangeScope.Pending());
    }

    public async Task DeleteAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct)
    {
        RequireAny(paths);
        await runner.RunAsync(ctx, P4Commands.Delete(change, paths), ct).ConfigureAwait(false);
        PublishFiles(paths);
    }

    /// <summary>Moves a file that is already opened for edit; the explorer opens the source first.</summary>
    public async Task MoveAsync(P4Context ctx, int change, string fromPath, string toPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(fromPath);
        ArgumentException.ThrowIfNullOrEmpty(toPath);
        await runner.RunAsync(ctx, P4Commands.Move(change, fromPath, toPath), ct).ConfigureAwait(false);
        PublishFiles([fromPath, toPath]);
    }

    public async Task SyncPathsAsync(
        P4Context ctx, IReadOnlyList<string> fileSpecs, IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        RequireAny(fileSpecs);
        var command = P4Commands.SyncPaths(fileSpecs) with { Priority = P4Priority.Background };
        var result = await runner.RunAsync(ctx, command, ct, throwOnError: false).ConfigureAwait(false);
        if (result.HasErrors)
        {
            throw new P4Exception(P4ErrorKind.Generic, string.Join("\n", result.Errors.Select(error => error.Text)), command);
        }

        // The full-workspace sync streams progress; a path sync is short enough to report its total once.
        var first = result.Records.FirstOrDefault();
        var filesDone = result.Records.Count;
        var totalFiles = first?.GetLong("totalFileCount");
        var bytesDone = result.Records.Sum(record => record.GetLong("fileSize") ?? 0);
        progress?.Report(new SyncProgress(filesDone, totalFiles, bytesDone, first?.GetLong("totalFileSize"), null));
        notifier.Publish(new ChangeScope.Have());
        // A sync can schedule resolves, so the pending list may have changed too.
        notifier.Publish(new ChangeScope.Pending());
    }

    public async Task RevertAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct)
    {
        RequireAny(paths);
        await runner.RunAsync(ctx, P4Commands.RevertFiles(paths), ct).ConfigureAwait(false);
        PublishFiles(paths);
    }

    private void PublishFiles(IReadOnlyList<string> paths)
    {
        notifier.Publish(new ChangeScope.Files(paths));
        notifier.Publish(new ChangeScope.Pending());
    }

    private static void RequireAny(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }
    }
}
