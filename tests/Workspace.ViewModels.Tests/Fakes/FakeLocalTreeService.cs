using System.Collections.Concurrent;
using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeLocalTreeService : ILocalTreeService
{
    public Func<string, bool, IReadOnlyList<DepotEntry>> Children { get; set; } = (_, _) => [];

    public ConcurrentQueue<(string Dir, bool ShowLocalOnly)> Requests { get; } = new();

    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<DepotEntry>> ListChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, bool showLocalOnly, CancellationToken ct)
    {
        Requests.Enqueue((clientDirPath, showLocalOnly));
        return Failure is { } e
            ? Task.FromException<IReadOnlyList<DepotEntry>>(e)
            : Task.FromResult(Children(clientDirPath, showLocalOnly));
    }

    public Task<IReadOnlyList<FileState>?> GetCachedFstatAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FileState>?>(null);
}
