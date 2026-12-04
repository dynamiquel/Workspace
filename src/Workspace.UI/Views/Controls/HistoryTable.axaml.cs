using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls;

/// <summary>
/// Shared history list: virtualized rows from the owner's <see cref="RowTemplate"/>, a header from
/// <see cref="HeaderTemplate"/>, auto "load more" near the end, click to open and right-click menus.
/// </summary>
public partial class HistoryTable : UserControl
{
    public static readonly StyledProperty<IDataTemplate?> HeaderTemplateProperty =
        AvaloniaProperty.Register<HistoryTable, IDataTemplate?>(nameof(HeaderTemplate));

    public static readonly StyledProperty<IDataTemplate?> RowTemplateProperty =
        AvaloniaProperty.Register<HistoryTable, IDataTemplate?>(nameof(RowTemplate));

    private HistoryTableViewModel? _table;
    private ScrollViewer? _scroll;

    public HistoryTable()
    {
        InitializeComponent();
        List.TemplateApplied += (_, _) => AttachScrollViewer();
        List.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        List.AddHandler(TappedEvent, OnListTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
    }

    public IDataTemplate? HeaderTemplate
    {
        get => GetValue(HeaderTemplateProperty);
        set => SetValue(HeaderTemplateProperty, value);
    }

    public IDataTemplate? RowTemplate
    {
        get => GetValue(RowTemplateProperty);
        set => SetValue(RowTemplateProperty, value);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
            _scroll = null;
        }

        _table = DataContext as HistoryTableViewModel;
    }

    private void AttachScrollViewer()
    {
        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
        }

        _scroll = List.FindDescendantOfType<ScrollViewer>();
        if (_scroll is not null)
        {
            _scroll.ScrollChanged += OnScrollChanged;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_table is not { CanLoadMore: true, IsLoading: false, IsLoadingMore: false } table || _scroll is null)
        {
            return;
        }

        const double LoadingDistance = 160;
        if (_scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - LoadingDistance)
        {
            _ = table.LoadMoreCommand.ExecuteAsync(null);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_table is null || e.Key != Key.Enter || List.SelectedItem is not HistoryRow row)
        {
            return;
        }

        _table.Activate(row);
        e.Handled = true;
    }

    private void OnListTapped(object? sender, TappedEventArgs e)
    {
        if (_table is null || RowAt(e.Source) is not { } row || IsInsideButton(e.Source))
        {
            return;
        }

        _table.Activate(row);
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_table?.ContextMenuBuilder is not { } build || RowAt(e.Source) is not { } row)
        {
            return;
        }

        var items = build(row);
        if (items.Count == 0)
        {
            return;
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Classes.Add("bound");
        menu.Open(List);
        e.Handled = true;
    }

    private static HistoryRow? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as HistoryRow;

    private static bool IsInsideButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
