using CommunityToolkit.Mvvm.ComponentModel;

namespace Workspace.ViewModels.Trees;

/// <summary>A row with a node: chevron, spinner and the node content. Non-generic so views can bind to it.</summary>
public abstract partial class FlatTreeNodeRow : FlatTreeRow
{
    private protected FlatTreeNodeRow(FlatTreeNodeRow? parent, bool hasChildren)
        : base(parent)
    {
        HasChildren = hasChildren;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChevron))]
    public partial bool HasChildren { get; internal set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; internal set; }

    /// <summary>The first load of the children is running; a background refresh of cached children is not shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChevron))]
    public partial bool IsLoading { get; internal set; }

    public bool ShowChevron => HasChildren && !IsLoading;

    /// <summary>The node, for the view's node template.</summary>
    public abstract object NodeContent { get; }
}
