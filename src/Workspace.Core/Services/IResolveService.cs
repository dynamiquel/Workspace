using Workspace.Core.Backend;

namespace Workspace.Core.Services;

public interface IResolveService
{
    /// <returns>Paths still unresolved.</returns>
    Task<IReadOnlyList<string>> AutoResolveAsync(P4Context ctx, int? change, IReadOnlyList<string>? paths, CancellationToken ct);
    Task<MergeInputs> GetMergeInputsAsync(P4Context ctx, string depotPath, CancellationToken ct);
    Task AcceptMergedAsync(P4Context ctx, string depotPath, string localPath, byte[] mergedBytes, CancellationToken ct);
    Task AcceptTheirsAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct);
    Task AcceptYoursAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct);

    /// <summary>
    /// Runs the external merge tool on temp copies plus the working file. Returns the new merged bytes when the tool
    /// exits 0 and changed the working file; null when it did not change it.
    /// </summary>
    Task<byte[]?> RunExternalMergeToolAsync(MergeInputs inputs, string commandLine, CancellationToken ct);
}
