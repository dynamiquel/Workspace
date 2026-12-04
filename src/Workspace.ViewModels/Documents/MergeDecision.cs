namespace Workspace.ViewModels.Documents;

/// <summary>What the result holds for one merge change.</summary>
public enum MergeDecision
{
    /// <summary>A conflict nobody picked yet; the result shows the base text.</summary>
    Undecided,
    Theirs,
    Yours,
    Both,

    /// <summary>Neither side's change; the base text.</summary>
    Base,

    /// <summary>The user edited the region in the result.</summary>
    Manual,
}
