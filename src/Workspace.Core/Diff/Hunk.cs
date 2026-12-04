namespace Workspace.Core.Diff;

/// <summary>One changed block. Starts are 0-based line indexes; a count of 0 is a pure insert or delete.</summary>
public sealed record Hunk(int Index, int LeftStart, int LeftCount, int RightStart, int RightCount);
