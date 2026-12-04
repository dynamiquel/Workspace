using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeHistoryService : IHistoryService
{
    public Func<P4Context, string, int?, int, CancellationToken, Task<IReadOnlyList<FileRevision>>>? FileHistory { get; set; }

    public Func<P4Context, string, int?, int, CancellationToken, Task<IReadOnlyList<ChangelistSummary>>>? FolderHistory { get; set; }

    public List<(string Path, int? Before, int Max)> FileCalls { get; } = [];

    public List<(string Path, int? Before, int Max)> FolderCalls { get; } = [];

    public Task<IReadOnlyList<FileRevision>> GetFileHistoryAsync(
        P4Context ctx, string path, int? beforeRev, int max, CancellationToken ct)
    {
        FileCalls.Add((path, beforeRev, max));
        return FileHistory is { } load ? load(ctx, path, beforeRev, max, ct) : Task.FromResult<IReadOnlyList<FileRevision>>([]);
    }

    public Task<IReadOnlyList<ChangelistSummary>> GetFolderHistoryAsync(
        P4Context ctx, string clientDirPath, int? beforeChange, int max, CancellationToken ct)
    {
        FolderCalls.Add((clientDirPath, beforeChange, max));
        return FolderHistory is { } load ? load(ctx, clientDirPath, beforeChange, max, ct) : Task.FromResult<IReadOnlyList<ChangelistSummary>>([]);
    }
}
