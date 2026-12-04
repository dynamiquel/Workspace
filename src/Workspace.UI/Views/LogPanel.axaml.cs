using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workspace.ViewModels.Shell;

namespace Workspace.UI.Views;

/// <summary>Keeps the newest line in view unless the user scrolled up to read older ones.</summary>
public partial class LogPanel : UserControl
{
    private const double BottomTolerance = 4;

    private INotifyCollectionChanged? _lines;
    private ScrollViewer? _scroll;
    private bool _follow = true;

    public LogPanel()
    {
        InitializeComponent();
        Lines.TemplateApplied += (_, _) => AttachScrollViewer();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_lines is not null)
        {
            _lines.CollectionChanged -= OnLinesChanged;
        }

        _lines = (DataContext as ShellViewModel)?.Log.Lines;
        if (_lines is not null)
        {
            _lines.CollectionChanged += OnLinesChanged;
        }
    }

    private void AttachScrollViewer()
    {
        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
        }

        _scroll = Lines.FindDescendantOfType<ScrollViewer>();
        if (_scroll is not null)
        {
            _scroll.ScrollChanged += OnScrollChanged;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // Only a scroll that did not come from new content changes whether we follow the end.
        if (_scroll is not null && e.ExtentDelta.Y == 0 && e.OffsetDelta.Y != 0)
        {
            _follow = _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - BottomTolerance;
        }
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_follow || e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_scroll is null)
            {
                AttachScrollViewer();
            }

            _scroll?.ScrollToEnd();
        }, DispatcherPriority.Background);
    }
}
