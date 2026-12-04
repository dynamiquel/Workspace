using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Menus;

namespace Workspace.UI.Views;

/// <summary>Tab strip gestures: double-click pins a preview tab, middle-click closes.</summary>
public partial class DocumentTabs : UserControl
{
    public DocumentTabs()
    {
        InitializeComponent();
        Tabs.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        Tabs.AddHandler(DoubleTappedEvent, OnTabDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        Tabs.AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && DocumentAt(e.Source) is { } document)
        {
            e.Handled = true;
            Documents()?.Close(document);
        }
    }

    private void OnTabDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DocumentAt(e.Source) is { } document)
        {
            Documents()?.Pin(document);
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DocumentAt(e.Source) is not { } document || Documents() is not { } documents)
        {
            return;
        }

        var index = documents.Documents.IndexOf(document);
        var items = new List<MenuItemViewModel>
        {
            new("Close", new RelayCommand(() => documents.Close(document))),
            MenuItemViewModel.Separator(),
            new("Close All Tabs", new RelayCommand(documents.CloseAll)),
            new("Close Other Tabs", new RelayCommand(() => documents.CloseOthers(document)),
                isEnabled: documents.Documents.Count > 1),
            new("Close Tabs to Left", new RelayCommand(() => documents.CloseToLeft(document)),
                isEnabled: index > 0),
            new("Close Tabs to Right", new RelayCommand(() => documents.CloseToRight(document)),
                isEnabled: index >= 0 && index < documents.Documents.Count - 1),
        };

        var menu = new ContextMenu { ItemsSource = items };
        menu.Classes.Add("bound");
        menu.Open(Tabs);
        e.Handled = true;
    }

    private DocumentsViewModel? Documents() => DataContext as DocumentsViewModel;

    private static IDocumentViewModel? DocumentAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as IDocumentViewModel;
}
