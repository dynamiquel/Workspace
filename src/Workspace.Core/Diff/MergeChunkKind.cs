namespace Workspace.Core.Diff;

/// <summary>What happened to one base-line region during a three-way merge.</summary>
public enum MergeChunkKind
{
    Unchanged,
    TheirsOnly,
    YoursOnly,

    /// <summary>Both sides made the same change; it appears once.</summary>
    Both,

    /// <summary>Both sides changed the same region differently.</summary>
    Conflict,
}
