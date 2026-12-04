using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeShelfMatchService : IShelfMatchService
{
    public IReadOnlyDictionary<string, ShelfMatch> Result { get; set; } = new Dictionary<string, ShelfMatch>();

    public Exception? Failure { get; set; }

    public List<ChangelistFiles> Calls { get; } = [];

    public Task<IReadOnlyDictionary<string, ShelfMatch>> ComputeAsync(
        P4Context ctx, ChangelistFiles cl, CancellationToken ct)
    {
        Calls.Add(cl);
        return Failure is { } e
            ? Task.FromException<IReadOnlyDictionary<string, ShelfMatch>>(e)
            : Task.FromResult(Result);
    }
}
