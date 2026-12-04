namespace Workspace.ViewModels.Documents;

/// <summary>A run of aligned rows.</summary>
public readonly record struct RowSpan(int Start, int Count)
{
    public int End => Start + Count;
}
