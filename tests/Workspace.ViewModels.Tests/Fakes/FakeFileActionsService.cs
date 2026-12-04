using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeFileActionsService : IFileActionsService
{
    public List<(string Action, int Change, IReadOnlyList<string> Paths)> Calls { get; } = [];

    public Exception? Failure { get; set; }

    public Task EditAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct) =>
        Record("edit", change, paths);

    public Task AddAsync(P4Context ctx, int change, IReadOnlyList<string> localPaths, CancellationToken ct) =>
        Record("add", change, localPaths);

    public Task DeleteAsync(P4Context ctx, int change, IReadOnlyList<string> paths, CancellationToken ct) =>
        Record("delete", change, paths);

    public Task MoveAsync(P4Context ctx, int change, string fromPath, string toPath, CancellationToken ct) =>
        Record("move", change, [fromPath, toPath]);

    public Task SyncPathsAsync(P4Context ctx, IReadOnlyList<string> fileSpecs, IProgress<SyncProgress>? progress, CancellationToken ct) =>
        Record("sync", 0, fileSpecs);

    public Task RevertAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct) =>
        Record("revert", 0, paths);

    private Task Record(string action, int change, IReadOnlyList<string> paths)
    {
        if (Failure is { } e)
        {
            return Task.FromException(e);
        }

        Calls.Add((action, change, paths));
        return Task.CompletedTask;
    }
}
