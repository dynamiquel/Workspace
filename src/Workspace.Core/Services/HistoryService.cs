using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>File and folder history from <c>filelog</c> and <c>changes</c>, one bounded page at a time.</summary>
public sealed class HistoryService(IP4Runner runner) : IHistoryService
{
    public async Task<IReadOnlyList<FileRevision>> GetFileHistoryAsync(
        P4Context ctx, string path, int? beforeRev, int max, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);

        var result = await runner.RunAsync(ctx, P4Commands.FileLog(path, beforeRev, max), ct).ConfigureAwait(false);
        return result.Records
                     .SelectMany(RecordMappers.ToFileRevisions)
                     .OrderByDescending(revision => revision.Rev)
                     .ToList();
    }

    public async Task<IReadOnlyList<ChangelistSummary>> GetFolderHistoryAsync(
        P4Context ctx, string clientDirPath, int? beforeChange, int max, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(clientDirPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);

        var result = await runner.RunAsync(ctx, P4Commands.FolderHistory(clientDirPath, beforeChange, max), ct).ConfigureAwait(false);
        return result.Records
                     .Select(RecordMappers.ToChangelistSummary)
                     .OrderByDescending(change => change.Number)
                     .ToList();
    }
}
