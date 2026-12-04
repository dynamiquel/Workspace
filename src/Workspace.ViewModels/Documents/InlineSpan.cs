namespace Workspace.ViewModels.Documents;

/// <summary>A highlighted character range in one editor line.</summary>
public readonly record struct InlineSpan(int Start, int Length);
