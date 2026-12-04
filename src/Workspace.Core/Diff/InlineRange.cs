namespace Workspace.Core.Diff;

/// <summary>A changed character range inside one line. <see cref="Line"/> is the 0-based line of that side.</summary>
public readonly record struct InlineRange(int Line, int Start, int Length);
