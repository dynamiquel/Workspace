namespace Workspace.Core.Diff;

/// <summary>
/// One merged region. <see cref="Lines"/> is the text to use for every kind except <see cref="MergeChunkKind.Conflict"/>,
/// where <see cref="TheirsLines"/> and <see cref="YoursLines"/> are the two choices. <see cref="BaseLines"/> is the
/// base text of the region (set by <see cref="ThreeWayMerge.Merge"/>).
/// </summary>
public sealed record MergeChunk(
    MergeChunkKind Kind,
    IReadOnlyList<string> Lines,
    IReadOnlyList<string>? TheirsLines = null,
    IReadOnlyList<string>? YoursLines = null,
    IReadOnlyList<string>? BaseLines = null);
