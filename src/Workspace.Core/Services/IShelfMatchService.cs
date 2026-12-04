using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IShelfMatchService
{
    Task<IReadOnlyDictionary<string, ShelfMatch>> ComputeAsync(P4Context ctx, ChangelistFiles cl, CancellationToken ct);
}
