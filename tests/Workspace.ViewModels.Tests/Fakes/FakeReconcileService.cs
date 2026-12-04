using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeReconcileService : IReconcileService
{
    public IReadOnlyList<ReconcileEntry> Preview { get; set; } = [];

    public List<(int Change, IReadOnlyList<ReconcileEntry> Entries)> Runs { get; } = [];

    public Task<IReadOnlyList<ReconcileEntry>> PreviewAsync(
        P4Context ctx, int change, string clientDirPath, string clientRoot, CancellationToken ct) =>
        Task.FromResult(Preview);

    public Task ReconcileAsync(P4Context ctx, int change, IReadOnlyList<ReconcileEntry> entries, CancellationToken ct)
    {
        Runs.Add((change, entries));
        return Task.CompletedTask;
    }
}
