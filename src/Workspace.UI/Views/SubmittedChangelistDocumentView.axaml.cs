using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views;

/// <summary>Clicking a submitted file opens its revision diff.</summary>
public partial class SubmittedChangelistDocumentView : UserControl
{
    public SubmittedChangelistDocumentView()
    {
        InitializeComponent();
        FileList.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        FileList.AddHandler(TappedEvent, OnTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        FileList.AddHandler(DoubleTappedEvent, OnDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FileList.SelectedItem is SubmittedFileRowViewModel row)
        {
            Model?.OpenFile(row, pin: true);
            e.Handled = true;
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: false);
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } row && !IsInsideButton(e.Source))
        {
            Model?.OpenFile(row, pin: true);
        }
    }

    private SubmittedChangelistDocumentViewModel? Model => DataContext as SubmittedChangelistDocumentViewModel;

    private static SubmittedFileRowViewModel? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as SubmittedFileRowViewModel;

    private static bool IsInsideButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
