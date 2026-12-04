using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Workspace.ViewModels.Shell;

namespace Workspace.UI.Views;

/// <summary>
/// Shell window. Splitter sizes and window placement live here because Grid definitions and window
/// bounds are not bindable; the ViewModel owns the values and persists them.
/// </summary>
public partial class MainWindow : Window
{
    private const double MinEditorWidth = 320;
    private const double MinEditorHeight = 120;
    private static readonly TimeSpan SaveOnCloseTimeout = TimeSpan.FromSeconds(2);

    private ShellViewModel? _shell;
    private PixelPoint? _normalPosition;
    private Size? _normalSize;
    private bool _closing;
    private bool _layoutSaved;

    public MainWindow()
    {
        InitializeComponent();
        Body.ColumnDefinitions[3].MinWidth = MinEditorWidth;
        EditorArea.RowDefinitions[1].MinHeight = MinEditorHeight;
        SideColumn.PropertyChanged += OnSideColumnChanged;
        LogRow.PropertyChanged += OnLogRowChanged;
        Activated += (_, _) => _shell?.PendingPanel.SetFocused(true);
        Deactivated += (_, _) => _shell?.PendingPanel.SetFocused(false);
        PositionChanged += (_, e) =>
        {
            if (WindowState == WindowState.Normal)
            {
                _normalPosition = e.Point;
            }
        };
    }

    private ColumnDefinition SideColumn => Body.ColumnDefinitions[1];

    private RowDefinition LogRow => EditorArea.RowDefinitions[3];

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_shell is not null)
        {
            _shell.PropertyChanged -= OnShellPropertyChanged;
        }

        _shell = DataContext as ShellViewModel;
        if (_shell is not null)
        {
            _shell.PropertyChanged += OnShellPropertyChanged;
            ApplyBounds(_shell.WindowBounds);
            ApplyPanelSizes();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty && WindowState == WindowState.Normal)
        {
            _normalSize = ClientSize;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _layoutSaved || _shell is null || e.CloseReason is WindowCloseReason.OSShutdown)
        {
            return;
        }

        // Hold the window open until the layout is written; Close() runs again afterwards.
        e.Cancel = true;
        if (!_closing)
        {
            _closing = true;
            _ = SaveLayoutAndCloseAsync(_shell);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_shell is not null)
        {
            _shell.PropertyChanged -= OnShellPropertyChanged;
        }
    }

    private async Task SaveLayoutAndCloseAsync(ShellViewModel shell)
    {
        try
        {
            shell.UpdateWindowBounds(CurrentBounds());
            await shell.SaveLayoutAsync().WaitAsync(SaveOnCloseTimeout);
        }
        catch (TimeoutException)
        {
            // A stalled disk must not keep the window open; the debounced save already ran.
        }
        finally
        {
            _layoutSaved = true;
            Close();
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.SidePanelCollapsed) or nameof(ShellViewModel.LogPanelVisible))
        {
            ApplyPanelSizes();
        }
    }

    private void ApplyPanelSizes()
    {
        if (_shell is null)
        {
            return;
        }

        SideColumn.MinWidth = _shell.SidePanelCollapsed ? 0 : ShellViewModel.MinSidePanelWidth;
        SideColumn.Width = new GridLength(_shell.SidePanelCollapsed ? 0 : _shell.SidePanelWidth);
        LogRow.MinHeight = _shell.LogPanelVisible ? ShellViewModel.MinLogPanelHeight : 0;
        LogRow.Height = new GridLength(_shell.LogPanelVisible ? _shell.LogPanelHeight : 0);
    }

    private void OnSideColumnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ColumnDefinition.WidthProperty && _shell is { SidePanelCollapsed: false } && SideColumn.Width.IsAbsolute
            && SideColumn.Width.Value >= ShellViewModel.MinSidePanelWidth)
        {
            _shell.SidePanelWidth = SideColumn.Width.Value;
        }
    }

    private void OnLogRowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RowDefinition.HeightProperty && _shell is { LogPanelVisible: true } && LogRow.Height.IsAbsolute
            && LogRow.Height.Value >= ShellViewModel.MinLogPanelHeight)
        {
            _shell.LogPanelHeight = LogRow.Height.Value;
        }
    }

    private void ApplyBounds(WindowBounds? bounds)
    {
        if (bounds is null)
        {
            return;
        }

        Width = Math.Max(bounds.Width, MinWidth);
        Height = Math.Max(bounds.Height, MinHeight);
        if (bounds is { X: { } x, Y: { } y } && IsOnScreen(new PixelPoint(x, y)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
        }

        if (bounds.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    // The title bar must be reachable, e.g. after a monitor was unplugged.
    private bool IsOnScreen(PixelPoint topLeft)
    {
        var grip = new PixelPoint(topLeft.X + 40, topLeft.Y + 10);
        return Screens.All.Any(screen => screen.WorkingArea.Contains(grip));
    }

    private WindowBounds CurrentBounds()
    {
        var position = _normalPosition ?? Position;
        var size = _normalSize ?? ClientSize;
        return new WindowBounds(position.X, position.Y, size.Width, size.Height, WindowState == WindowState.Maximized);
    }
}
