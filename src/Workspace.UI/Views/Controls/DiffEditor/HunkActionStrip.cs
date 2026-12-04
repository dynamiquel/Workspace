using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Workspace.UI.Themes;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>
/// The strip between the two diff panes: bridges each change across and, when the right side is editable, offers a
/// "revert this change" arrow that copies the left block over the right one.
/// </summary>
public sealed class HunkActionStrip : Control
{
    private IReadOnlyList<RowSpan> _hunks = [];
    private int _hover = -1;

    public HunkActionStrip()
    {
        Width = 26;
        ClipToBounds = true;
    }

    /// <summary>Raised with the hunk index whose arrow was clicked.</summary>
    public event EventHandler<int>? RevertRequested;

    /// <summary>Raised with the hunk index whose band was clicked.</summary>
    public event EventHandler<int>? HunkSelected;

    public Func<double, double>? RowToViewY { get; set; }

    public double RowHeight { get; set; } = 18;

    public bool CanRevert { get; set; }

    public int CurrentHunk { get; set; } = -1;

    public ToneBrushes Brushes { get; set; } = ToneBrushes.Empty;

    public void SetHunks(IReadOnlyList<RowSpan> hunks)
    {
        _hunks = hunks ?? [];
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = Bounds;
        context.FillRectangle(Avalonia.Media.Brushes.Transparent, new Rect(bounds.Size));
        if (RowToViewY is null)
        {
            return;
        }

        var half = bounds.Width / 2;
        for (var index = 0; index < _hunks.Count; index++)
        {
            var (top, bottom) = Extent(index);
            if (bottom < 0 || top > bounds.Height)
            {
                continue;
            }

            if (Brushes.Line(LineTone.Removed) is { } removed)
            {
                context.FillRectangle(removed, new Rect(0, top, half, bottom - top));
            }

            if (Brushes.Line(LineTone.Inserted) is { } inserted)
            {
                context.FillRectangle(inserted, new Rect(half, top, half, bottom - top));
            }

            if (index == CurrentHunk)
            {
                context.FillRectangle(Brushes.Accent, new Rect(0, top, bounds.Width, 1));
                context.FillRectangle(Brushes.Accent, new Rect(0, bottom - 1, bounds.Width, 1));
            }

            if (CanRevert)
            {
                var arrow = ArrowRect(top);
                if (index == _hover)
                {
                    context.DrawRectangle(Brushes.Header, null, arrow, 3, 3);
                }

                var glyph = new FormattedText(
                    Codicons.ArrowRight, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Brushes.IconFont),
                    Math.Min(14, RowHeight - 2), index == _hover ? Brushes.LineNumberCurrent : Brushes.HeaderText);
                context.DrawText(glyph, new Point(arrow.X + (arrow.Width - glyph.Width) / 2, arrow.Y + (arrow.Height - glyph.Height) / 2));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hover = CanRevert ? HitArrow(e.GetPosition(this)) : -1;
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = hover >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            ToolTip.SetTip(this, hover >= 0 ? "Revert this change" : null);
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover >= 0)
        {
            _hover = -1;
            ToolTip.SetTip(this, null);
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        var arrow = CanRevert ? HitArrow(point) : -1;
        if (arrow >= 0)
        {
            RevertRequested?.Invoke(this, arrow);
            e.Handled = true;
            return;
        }

        for (var index = 0; index < _hunks.Count; index++)
        {
            var (top, bottom) = Extent(index);
            if (point.Y >= top && point.Y < bottom)
            {
                HunkSelected?.Invoke(this, index);
                e.Handled = true;
                return;
            }
        }
    }

    private (double Top, double Bottom) Extent(int index)
    {
        var hunk = _hunks[index];
        var top = RowToViewY!(hunk.Start);
        var bottom = RowToViewY(hunk.End);
        return (top, Math.Max(bottom, top + 2));
    }

    private Rect ArrowRect(double top)
    {
        var size = Math.Min(Bounds.Width - 4, RowHeight);
        return new Rect((Bounds.Width - size) / 2, top + (RowHeight - size) / 2, size, size);
    }

    private int HitArrow(Point point)
    {
        if (RowToViewY is null)
        {
            return -1;
        }

        for (var index = 0; index < _hunks.Count; index++)
        {
            if (ArrowRect(Extent(index).Top).Inflate(2).Contains(point))
            {
                return index;
            }
        }

        return -1;
    }
}
