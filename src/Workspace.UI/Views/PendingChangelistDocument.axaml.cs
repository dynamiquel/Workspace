using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Workspace.UI.Views.Controls;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views;

/// <summary>File clicks open diffs; dragging selected opened files starts a move to another CL card.</summary>
public partial class PendingChangelistDocument : UserControl
{
    private PointerPressedEventArgs? _press;
    private Point _pressPoint;
    private ChangelistFileRowViewModel? _pressRow;
    private bool _dragging;

    public PendingChangelistDocument()
    {
        InitializeComponent();
        OpenedList.AddHandler(PointerPressedEvent, OnListPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        OpenedList.AddHandler(PointerMovedEvent, OnListPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        OpenedList.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        OpenedList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        OpenedList.AddHandler(TappedEvent, OnOpenedTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        OpenedList.AddHandler(DoubleTappedEvent, OnOpenedDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        OpenedList.AddHandler(ContextRequestedEvent, OnListContextRequested, RoutingStrategies.Tunnel);

        ShelvedList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        ShelvedList.AddHandler(TappedEvent, OnShelvedTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        ShelvedList.AddHandler(DoubleTappedEvent, OnShelvedDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        ShelvedList.AddHandler(ContextRequestedEvent, OnListContextRequested, RoutingStrategies.Tunnel);
    }

    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not ListBox list || RowAt(e.Source) is not { } row || Model is not { } model)
        {
            return;
        }

        if (list.SelectedItems is not { } selected || !selected.Contains(row))
        {
            list.SelectedItem = row;
        }

        var rows = list.SelectedItems?.OfType<ChangelistFileRowViewModel>().ToList() ?? [row];
        if (model.BuildFileMenu(rows) is not { Count: > 0 } items)
        {
            return;
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Classes.Add("bound");
        menu.Open(list);
        e.Handled = true;
    }

    private PendingChangelistDocumentViewModel? Model => DataContext as PendingChangelistDocumentViewModel;

    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
            || RowAt(e.Source) is not { } row || IsInsideButton(e.Source))
        {
            return;
        }

        _press = e;
        _pressPoint = e.GetPosition(list);
        _pressRow = row;
    }

    private void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragging || _press is null || _pressRow is null
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var delta = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4)
        {
            return;
        }

        var rows = OpenedList.SelectedItems?.OfType<ChangelistFileRowViewModel>().ToList() ?? [];
        if (!rows.Contains(_pressRow))
        {
            rows = [_pressRow];
        }

        var paths = rows.Select(row => row.DepotPath).Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        var press = _press;
        _press = null;
        _dragging = true;
        _ = DragAsync(press, paths);
    }

    private async Task DragAsync(PointerPressedEventArgs press, IReadOnlyList<string> paths)
    {
        try
        {
            await DragDrop.DoDragDropAsync(press, ChangelistDragDrop.Create(paths), DragDropEffects.Move);
        }
        catch (Exception)
        {
            // A platform without drag support is not an error; the move can still be done from the context menu.
        }
        finally
        {
            _dragging = false;
        }
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _press = null;
        _pressRow = null;
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (sender is ListBox { SelectedItem: ChangelistFileRowViewModel row })
        {
            Model?.OpenFile(row, pin: true);
            e.Handled = true;
        }
    }

    private void OnOpenedTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: false);
        }
    }

    private void OnOpenedDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: true);
        }
    }

    private void OnShelvedTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: false);
        }
    }

    private void OnShelvedDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: true);
        }
    }

    private static ChangelistFileRowViewModel? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ChangelistFileRowViewModel;

    private static bool IsInsideButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
