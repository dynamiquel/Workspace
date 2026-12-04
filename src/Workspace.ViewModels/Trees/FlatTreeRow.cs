using CommunityToolkit.Mvvm.ComponentModel;

namespace Workspace.ViewModels.Trees;

/// <summary>One row of a <see cref="FlatTreeViewModel"/>'s flattened list. UI-thread only.</summary>
public abstract class FlatTreeRow : ObservableObject
{
    public const double IndentWidth = 16;

    private protected FlatTreeRow(FlatTreeNodeRow? parent)
    {
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    public FlatTreeNodeRow? Parent { get; }

    public int Depth { get; }

    /// <summary>Left indent in pixels.</summary>
    public double Indent => Depth * IndentWidth;
}

/// <summary>A row holding a <typeparamref name="TNode"/>.</summary>
public sealed partial class FlatTreeRow<TNode> : FlatTreeNodeRow
    where TNode : notnull
{
    internal FlatTreeRow(FlatTreeRow<TNode>? parent, TNode node, bool hasChildren)
        : base(parent, hasChildren)
    {
        Node = node;
    }

    /// <summary>Replaced in place when a reload returns a changed node with the same identity.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NodeContent))]
    public partial TNode Node { get; internal set; }

    public override object NodeContent => Node;

    public new FlatTreeRow<TNode>? Parent => (FlatTreeRow<TNode>?)base.Parent;

    /// <summary>Loaded children, kept while collapsed so re-expanding is instant. Null until a load succeeds.</summary>
    internal List<FlatTreeRow<TNode>>? Children { get; set; }

    internal CancellationTokenSource? LoadCts { get; set; }

    internal Task? LoadTask { get; set; }

    internal FlatTreeErrorRow? ErrorRow { get; set; }

    /// <summary>Removed from its parent by a reload; never shown again.</summary>
    internal bool IsDetached { get; set; }
}
