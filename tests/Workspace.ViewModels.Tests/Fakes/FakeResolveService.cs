using Workspace.Core.Backend;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeResolveService : IResolveService
{
    public Func<P4Context, int?, IReadOnlyList<string>?, CancellationToken, Task<IReadOnlyList<string>>>? AutoResolve { get; set; }

    public IReadOnlyList<string> Unresolved { get; set; } = [];

    public List<(int? Change, IReadOnlyList<string>? Paths)> AutoResolveCalls { get; } = [];

    public List<IReadOnlyList<string>> AcceptTheirsCalls { get; } = [];

    public List<IReadOnlyList<string>> AcceptYoursCalls { get; } = [];

    public List<(string DepotPath, string LocalPath, byte[] Bytes)> AcceptedMerges { get; } = [];

    public MergeInputs Inputs { get; set; } = new("//demo/Dev/a.cpp", "/ws/a.cpp", [], [], [], "", "");

    public Task<IReadOnlyList<string>> AutoResolveAsync(
        P4Context ctx, int? change, IReadOnlyList<string>? paths, CancellationToken ct)
    {
        AutoResolveCalls.Add((change, paths));
        return AutoResolve is { } run ? run(ctx, change, paths, ct) : Task.FromResult(Unresolved);
    }

    public Task<MergeInputs> GetMergeInputsAsync(P4Context ctx, string depotPath, CancellationToken ct) =>
        Task.FromResult(Inputs);

    public Task AcceptMergedAsync(P4Context ctx, string depotPath, string localPath, byte[] mergedBytes, CancellationToken ct)
    {
        AcceptedMerges.Add((depotPath, localPath, mergedBytes));
        return Task.CompletedTask;
    }

    public Task AcceptTheirsAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct)
    {
        AcceptTheirsCalls.Add(paths);
        return Task.CompletedTask;
    }

    public Task AcceptYoursAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct)
    {
        AcceptYoursCalls.Add(paths);
        return Task.CompletedTask;
    }

    public Task<byte[]?> RunExternalMergeToolAsync(MergeInputs inputs, string commandLine, CancellationToken ct) =>
        Task.FromResult<byte[]?>(null);
}
