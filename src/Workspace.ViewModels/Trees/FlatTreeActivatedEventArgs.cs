namespace Workspace.ViewModels.Trees;

/// <summary>A node was opened: a single click previews (<see cref="Pin"/> false), Enter or a double click pins.</summary>
public sealed class FlatTreeActivatedEventArgs<TNode>(TNode node, bool pin) : EventArgs
{
    public TNode Node { get; } = node;

    public bool Pin { get; } = pin;
}
