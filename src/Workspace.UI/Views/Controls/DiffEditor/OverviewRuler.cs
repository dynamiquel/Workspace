using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>Whole-file map of changes beside the editors (VS Code overview ruler); click or drag to scroll there.</summary>
public sealed class OverviewRuler : Control
{
    private IReadOnlyList<RulerMark> _marks = [];
    private double _totalRows = 1;
    private double _viewportTop;
    private double _viewportRows;
    private bool _dragging;

    public OverviewRuler()
    {
        Width = 14;
        Cursor = new Cursor(StandardCursorType.Arrow);
        ClipToBounds = true;
    }

    /// <summary>Raised with the row to put at the top of the viewport.</summary>
    public event EventHandler<double>? RowRequested;

    public IBrush? ViewportBrush { get; set; }

    public void SetMarks(IReadOnlyList<RulerMark> marks, double totalRows)
    {
        _marks = marks ?? [];
        _totalRows = Math.Max(1, totalRows);
        InvalidateVisual();
    }

    public void SetViewport(double topRow, double rows)
    {
        if (Math.Abs(topRow - _viewportTop) < 0.01 && Math.Abs(rows - _viewportRows) < 0.01)
        {
            return;
        }

        _viewportTop = topRow;
        _viewportRows = rows;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = Bounds;
        context.FillRectangle(Brushes.Transparent, new Rect(bounds.Size));
        if (bounds.Height <= 0)
        {
            return;
        }

        var scale = bounds.Height / Math.Max(_totalRows, _viewportRows);
        var half = bounds.Width / 2;
        foreach (var mark in _marks)
        {
            var (x, width) = mark.Lane switch
            {
                0 => (1.0, half - 1),
                1 => (half, half - 1),
                _ => (1.0, bounds.Width - 2),
            };
            context.FillRectangle(mark.Brush, new Rect(x, mark.Row * scale, width, Math.Max(2, mark.Rows * scale)));
        }

        if (ViewportBrush is { } viewport && _viewportRows > 0)
        {
            context.FillRectangle(viewport, new Rect(0, _viewportTop * scale, bounds.Width, Math.Max(6, _viewportRows * scale)));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(this);
        Request(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging)
        {
            Request(e.GetPosition(this).Y);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void Request(double y)
    {
        var height = Bounds.Height;
        if (height <= 0)
        {
            return;
        }

        var row = y / height * Math.Max(_totalRows, _viewportRows) - _viewportRows / 2;
        RowRequested?.Invoke(this, Math.Max(0, row));
    }
}
