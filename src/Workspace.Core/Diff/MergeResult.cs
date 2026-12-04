namespace Workspace.Core.Diff;

/// <summary>The chunk list from <see cref="ThreeWayMerge.Merge"/>.</summary>
public sealed record MergeResult(IReadOnlyList<MergeChunk> Chunks)
{
    public bool HasConflicts => Chunks.Any(chunk => chunk.Kind == MergeChunkKind.Conflict);

    public int ConflictCount => Chunks.Count(chunk => chunk.Kind == MergeChunkKind.Conflict);
}
