using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Workspace.ViewModels.Trees;

namespace Workspace.UI.Views.Controls;

/// <summary>
/// Shows a <see cref="FlatTreeViewModel"/>. The owner supplies <see cref="NodeTemplate"/> for the node
/// content. Click previews, double click or Enter pins, the chevron toggles, Left/Right collapse and expand, F5
/// reloads. Up/Down are the list's own.
/// </summary>
public partial class FlatTreeView : UserControl
{
    public static readonly StyledProperty<IDataTemplate?> NodeTemplateProperty =
        AvaloniaProperty.Register<FlatTreeView, IDataTemplate?>(nameof(NodeTemplate));

    private FlatTreeViewModel? _tree;

    public FlatTreeView()
    {
        InitializeComponent();
        List.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        List.AddHandler(TappedEvent, OnListTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(DoubleTappedEvent, OnListDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
    }

    public IDataTemplate? NodeTemplate
    {
        get => GetValue(NodeTemplateProperty);
        set => SetValue(NodeTemplateProperty, value);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_tree is not null)
        {
            _tree.ScrollIntoViewRequested -= OnScrollIntoViewRequested;
        }

        _tree = DataContext as FlatTreeViewModel;
        if (_tree is not null)
        {
            _tree.ScrollIntoViewRequested += OnScrollIntoViewRequested;
        }
    }

    private void OnScrollIntoViewRequested(object? sender, FlatTreeRow row) => List.ScrollIntoView(row);

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_tree is null || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Right:
                _ = _tree.ExpandOrSelectFirstChildAsync();
                break;
            case Key.Left:
                _tree.CollapseOrSelectParent();
                break;
            case Key.Enter:
                _ = _tree.ActivateSelectedAsync();
                break;
            case Key.F5:
                _ = _tree.RefreshSelectedAsync();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnListTapped(object? sender, TappedEventArgs e)
    {
        if (_tree is null || RowAt(e.Source) is not { } row || IsInside<Button>(e.Source))
        {
            return;
        }

        if (row is FlatTreeNodeRow nodeRow && IsInChevron(e.Source))
        {
            _ = _tree.ToggleAsync(nodeRow);
            return;
        }

        _tree.Activate(row, pin: false);
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_tree is not null && RowAt(e.Source) is { } row && !IsInside<Button>(e.Source) && !IsInChevron(e.Source))
        {
            _tree.Activate(row, pin: true);
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_tree?.ContextMenuBuilder is not { } build || RowAt(e.Source) is not { } row)
        {
            return;
        }

        _tree.SelectedRow = row;
        if (build(row) is not { Count: > 0 } items)
        {
            return;
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Classes.Add("bound");
        menu.Open(List);
        e.Handled = true;
    }

    private static FlatTreeRow? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as FlatTreeRow;

    private static bool IsInChevron(object? source)
    {
        for (var visual = source as Visual; visual is not null and not ListBoxItem; visual = visual.GetVisualParent())
        {
            if (visual is Panel panel && panel.Classes.Contains("treeChevron"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInside<T>(object? source)
        where T : Visual =>
        (source as Visual)?.FindAncestorOfType<T>(includeSelf: true) is { } found
        && found.FindAncestorOfType<ListBoxItem>() is not null;
}
