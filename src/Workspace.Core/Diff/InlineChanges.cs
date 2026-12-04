namespace Workspace.Core.Diff;

/// <summary>Word-level changes inside the hunks of a line diff, per side.</summary>
public sealed record InlineChanges(IReadOnlyList<InlineRange> Left, IReadOnlyList<InlineRange> Right)
{
    public static InlineChanges Empty { get; } = new([], []);
}
