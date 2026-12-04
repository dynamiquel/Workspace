namespace Workspace.Core.Diff;

public sealed record DiffModel(IReadOnlyList<DiffRow> Rows, IReadOnlyList<Hunk> Hunks);
