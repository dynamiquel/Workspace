using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using AvaloniaEdit.Rendering;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>
/// Draws the action bar (check boxes, accept links, status) in the header row above each merge change, like the VS
/// Code merge editor's code lenses. Only the bars are hit-testable; clicks elsewhere reach the editor.
/// </summary>
public sealed class ChunkHeaderLayer : Control, ICustomHitTest
{
    private const double ItemGap = 14;
    private readonly AlignedEditor _editor;
    private readonly MergePane _pane;
    private readonly List<(Rect Bounds, MergeHeaderAction Action)> _targets = [];
    private readonly List<Rect> _bars = [];
    private IReadOnlyList<RowSpan> _blocks = [];
    private IReadOnlyList<MergeChunkViewModel?> _states = [];
    private MergeHeaderAction? _hover;

    public ChunkHeaderLayer(AlignedEditor editor, MergePane pane)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        _pane = pane;
        ClipToBounds = true;
        editor.TextView.ScrollOffsetChanged += (_, _) => InvalidateVisual();
        editor.TextView.VisualLinesChanged += (_, _) => InvalidateVisual();
    }

    public ToneBrushes Brushes { get; set; } = ToneBrushes.Empty;

    public double FontSize { get; set; } = 12;

    public int CurrentChunk { get; set; } = -1;

    /// <summary>Installs the layer above the editor's text.</summary>
    public static ChunkHeaderLayer Install(AlignedEditor editor, MergePane pane)
    {
        var layer = new ChunkHeaderLayer(editor, pane);
        editor.TextView.InsertLayer(layer, KnownLayer.Caret, LayerInsertionPosition.Above);
        return layer;
    }

    public void SetChunks(IReadOnlyList<RowSpan> blocks, IReadOnlyList<MergeChunkViewModel?> states)
    {
        _blocks = blocks ?? [];
        _states = states ?? [];
        InvalidateVisual();
    }

    public bool HitTest(Point point) => _bars.Any(bar => bar.Contains(point));

    public override void Render(DrawingContext context)
    {
        _targets.Clear();
        _bars.Clear();
        var rowHeight = _editor.RowHeight;
        var width = Bounds.Width;
        var count = Math.Min(_blocks.Count, _states.Count);
        for (var index = 0; index < count; index++)
        {
            if (_states[index] is not { } state)
            {
                continue;
            }

            var top = _editor.RowToViewY(_blocks[index].Start);
            if (top + rowHeight < 0 || top > Bounds.Height)
            {
                continue;
            }

            var bar = new Rect(0, top, width, rowHeight);
            _bars.Add(bar);
            context.FillRectangle(Brushes.EditorBackground, bar);
            context.FillRectangle(Brushes.Header, bar);
            var marker = Brushes.Marker(_pane switch
            {
                MergePane.Theirs => state.HasTheirsChange ? LineTone.Incoming : LineTone.None,
                MergePane.Yours => state.HasYoursChange ? LineTone.Current : LineTone.None,
                _ => state.ResultTone,
            });
            if (marker is not null)
            {
                context.FillRectangle(marker, new Rect(0, top, 3, rowHeight));
            }

            if (index == CurrentChunk)
            {
                context.FillRectangle(Brushes.Accent, new Rect(0, top + rowHeight - 1, width, 1));
            }

            var actions = _pane switch
            {
                MergePane.Theirs => state.TheirsActions,
                MergePane.Yours => state.YoursActions,
                _ => state.ResultActions,
            };
            var x = 12.0;
            foreach (var action in actions)
            {
                x = DrawAction(context, action, x, top, rowHeight) + ItemGap;
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hover = Target(e.GetPosition(this));
        if (!Equals(hover, _hover))
        {
            _hover = hover;
            Cursor = hover is not null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover is not null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Target(e.GetPosition(this)) is { Command: { } command } && command.CanExecute(null))
        {
            command.Execute(null);
        }

        // Header bars are not text; keep the editor from placing the caret there.
        e.Handled = true;
    }

    private MergeHeaderAction? Target(Point point)
    {
        foreach (var (bounds, action) in _targets)
        {
            if (bounds.Contains(point))
            {
                return action;
            }
        }

        return null;
    }

    private double DrawAction(DrawingContext context, MergeHeaderAction action, double x, double top, double rowHeight)
    {
        var hovered = _hover is not null && _hover == action;
        var start = x;
        var middle = top + rowHeight / 2;
        if (action.IsChecked is { } isChecked)
        {
            var size = Math.Round(Math.Min(12, rowHeight - 6));
            var box = new Rect(x, Math.Round(middle - size / 2), size, size);
            var tone = Brushes.Marker(action.Tone) ?? Brushes.Link;
            context.DrawRectangle(isChecked ? tone : null, new Pen(tone, 1), box, 2, 2);
            if (isChecked)
            {
                var pen = new Pen(Brushes.EditorBackground, 1.6, lineCap: PenLineCap.Round);
                context.DrawLine(pen, new Point(box.X + size * 0.22, box.Y + size * 0.52), new Point(box.X + size * 0.42, box.Y + size * 0.72));
                context.DrawLine(pen, new Point(box.X + size * 0.42, box.Y + size * 0.72), new Point(box.X + size * 0.78, box.Y + size * 0.3));
            }

            x += size + 5;
        }
        else if (action.Command is null)
        {
            var dot = Brushes.Marker(action.Tone);
            if (dot is not null)
            {
                context.DrawEllipse(dot, null, new Point(x + 3, middle), 3, 3);
                x += 11;
            }
        }

        var brush = action.Command is null
            ? Brushes.HeaderText
            : action.IsChecked is not null ? Brushes.LineNumberCurrent : Brushes.Link;
        var text = new FormattedText(
            action.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Brushes.UiFont), FontSize, brush);
        var textTop = middle - text.Height / 2;
        context.DrawText(text, new Point(x, textTop));
        if (hovered && action.Command is not null)
        {
            context.FillRectangle(brush, new Rect(x, textTop + text.Baseline + 1.5, text.Width, 1));
        }

        x += text.Width;
        if (action.Command is not null)
        {
            _targets.Add((new Rect(start - 2, top, x - start + 4, rowHeight), action));
        }

        return x;
    }
}
