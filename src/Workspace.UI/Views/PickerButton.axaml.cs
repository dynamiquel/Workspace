using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workspace.ViewModels.TopBar;

namespace Workspace.UI.Views;

/// <summary>
/// A <see cref="PickerViewModel"/> dropdown. Keyboard: type to filter, Down moves into the list, Enter picks the
/// highlighted (or first) row, Esc closes.
/// </summary>
public partial class PickerButton : UserControl
{
    public static readonly StyledProperty<string> IconProperty = AvaloniaProperty.Register<PickerButton, string>(nameof(Icon), "");

    private PickerViewModel? _picker;

    public PickerButton()
    {
        InitializeComponent();
        PickerFlyout.Opened += OnPopupOpened;
        FilterBox.AddHandler(KeyDownEvent, OnFilterKeyDown, RoutingStrategies.Tunnel);
        Items.AddHandler(KeyDownEvent, OnItemsKeyDown, RoutingStrategies.Tunnel);
        Items.AddHandler(TappedEvent, OnItemTapped, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private FlyoutBase PickerFlyout => OpenButton.Flyout!;

    /// <summary>Codicon shown before the label.</summary>
    public string Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_picker is not null)
        {
            _picker.CloseRequested -= OnCloseRequested;
        }

        _picker = DataContext as PickerViewModel;
        if (_picker is not null)
        {
            _picker.CloseRequested += OnCloseRequested;
        }
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        _picker?.OpenCommand.Execute(null);
        Dispatcher.UIThread.Post(() => FilterBox.Focus(), DispatcherPriority.Input);
    }

    private void OnCloseRequested(object? sender, EventArgs e) => PickerFlyout.Hide();

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Pick(Items.SelectedItem as PickerItemViewModel);
                break;
            case Key.Down when Items.ItemCount > 0:
                e.Handled = true;
                Items.SelectedIndex = Math.Max(Items.SelectedIndex, 0);
                Items.ContainerFromIndex(Items.SelectedIndex)?.Focus(NavigationMethod.Directional);
                break;
        }
    }

    private void OnItemsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Pick(Items.SelectedItem as PickerItemViewModel);
        }
    }

    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is PickerItemViewModel item)
        {
            Pick(item);
        }
    }

    private void Pick(PickerItemViewModel? item) => _picker?.PickCommand.Execute(item);
}
