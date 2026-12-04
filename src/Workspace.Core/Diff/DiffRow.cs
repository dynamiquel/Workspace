namespace Workspace.Core.Diff;

/// <summary>One aligned side-by-side row. Line numbers are 1-based and null on a <see cref="DiffLineKind.Filler"/> side.</summary>
public sealed record DiffRow(
    DiffLineKind LeftKind,
    int? LeftLineNumber,
    string LeftText,
    DiffLineKind RightKind,
    int? RightLineNumber,
    string RightText,
    int? HunkIndex);
