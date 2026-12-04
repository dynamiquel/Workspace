using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeChangelistService : IChangelistService
{
    public Func<P4Context, bool, CancellationToken, Task<IReadOnlyList<PendingChangelist>>>? Pending { get; set; }

    public IReadOnlyList<PendingChangelist> PendingResult { get; set; } = [];

    public IReadOnlyList<PendingChangelist>? CachedPending { get; set; }

    public Func<P4Context, int, CancellationToken, Task<ChangelistFiles>>? PendingFiles { get; set; }

    public Func<P4Context, string?, int?, int, CancellationToken, Task<IReadOnlyList<ChangelistSummary>>>? Submitted { get; set; }

    public Func<P4Context, int, CancellationToken, Task<SubmittedChangelist>>? SubmittedDetail { get; set; }

    public List<(string? User, int? Before, int Max)> SubmittedCalls { get; } = [];

    public List<int> Described { get; } = [];

    public List<(bool AllMyClients, CancellationToken Token)> PendingCalls { get; } = [];

    public List<int> PendingFilesCalls { get; } = [];

    public List<(int Into, IReadOnlyList<string> Paths)> ReopenCalls { get; } = [];

    public List<string> CreatedDescriptions { get; } = [];

    public List<(int Change, string Description)> SetDescriptions { get; } = [];

    public List<int> DeleteCalls { get; } = [];

    public List<(int Change, IReadOnlyList<string>? Paths, bool UnchangedOnly)> Reverts { get; } = [];

    public List<(int Change, IReadOnlyList<string>? Paths)> Shelves { get; } = [];

    public List<(int Change, IReadOnlyList<string>? Paths)> DeletedShelves { get; } = [];

    public List<(int From, int Into, IReadOnlyList<string>? Paths)> Unshelves { get; } = [];

    public List<int> SubmitCalls { get; } = [];

    public Queue<Exception> SubmitFailures { get; } = new();

    public Task<IReadOnlyList<PendingChangelist>> GetPendingAsync(P4Context ctx, bool allMyClients, CancellationToken ct)
    {
        PendingCalls.Add((allMyClients, ct));
        return Pending is { } load ? load(ctx, allMyClients, ct) : Task.FromResult(PendingResult);
    }

    public IReadOnlyList<ChangelistSummary> PendingSummaries { get; set; } = [];

    public Task<IReadOnlyList<ChangelistSummary>> GetPendingSummariesAsync(P4Context ctx, CancellationToken ct) =>
        Task.FromResult(PendingSummaries);

    public Task<IReadOnlyList<PendingChangelist>?> GetCachedPendingAsync(P4Context ctx, bool allMyClients, CancellationToken ct) =>
        Task.FromResult(CachedPending);

    public Task<ChangelistFiles> GetPendingFilesAsync(P4Context ctx, int change, CancellationToken ct)
    {
        PendingFilesCalls.Add(change);
        return PendingFiles is { } load ? load(ctx, change, ct) : Task.FromResult(DefaultFiles(change));
    }

    public Task<IReadOnlyList<ChangelistSummary>> GetSubmittedAsync(
        P4Context ctx, string? user, int? beforeChange, int max, CancellationToken ct)
    {
        SubmittedCalls.Add((user, beforeChange, max));
        return Submitted is { } load ? load(ctx, user, beforeChange, max, ct) : Task.FromResult<IReadOnlyList<ChangelistSummary>>([]);
    }

    public Task<SubmittedChangelist> DescribeSubmittedAsync(P4Context ctx, int change, CancellationToken ct)
    {
        Described.Add(change);
        return SubmittedDetail is { } load
            ? load(ctx, change, ct)
            : Task.FromResult(new SubmittedChangelist(
                new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Submitted", ChangelistStatus.Submitted, false),
                []));
    }

    public Task<int> CreateAsync(P4Context ctx, string description, CancellationToken ct)
    {
        CreatedDescriptions.Add(description);
        return Task.FromResult(100 + CreatedDescriptions.Count);
    }

    public Task SetDescriptionAsync(P4Context ctx, int change, string description, CancellationToken ct)
    {
        SetDescriptions.Add((change, description));
        return Task.CompletedTask;
    }

    public Task DeleteAsync(P4Context ctx, int change, CancellationToken ct)
    {
        DeleteCalls.Add(change);
        return Task.CompletedTask;
    }

    public Task SubmitAsync(P4Context ctx, int change, CancellationToken ct)
    {
        SubmitCalls.Add(change);
        return SubmitFailures.Count > 0 ? Task.FromException(SubmitFailures.Dequeue()) : Task.CompletedTask;
    }

    public Task RevertAsync(
        P4Context ctx, int change, IReadOnlyList<string>? depotPaths, bool unchangedOnly, CancellationToken ct)
    {
        Reverts.Add((change, depotPaths, unchangedOnly));
        return Task.CompletedTask;
    }

    public Task ShelveAsync(P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        Shelves.Add((change, depotPaths));
        return Task.CompletedTask;
    }

    public Task DeleteShelfAsync(P4Context ctx, int change, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        DeletedShelves.Add((change, depotPaths));
        return Task.CompletedTask;
    }

    public Task UnshelveAsync(
        P4Context ctx, int fromChange, int intoChange, IReadOnlyList<string>? depotPaths, CancellationToken ct)
    {
        Unshelves.Add((fromChange, intoChange, depotPaths));
        return Task.CompletedTask;
    }

    public Task ReopenAsync(P4Context ctx, int intoChange, IReadOnlyList<string> depotPaths, CancellationToken ct)
    {
        ReopenCalls.Add((intoChange, depotPaths));
        return Task.CompletedTask;
    }

    private static ChangelistFiles DefaultFiles(int change) => new(
        new ChangelistSummary(change, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Description",
                              ChangelistStatus.Pending, false),
        [],
        []);
}
