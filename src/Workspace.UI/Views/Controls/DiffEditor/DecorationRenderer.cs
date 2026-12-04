using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>Line tints, word highlights, the current-change accent and hatched spacer rows behind the text.</summary>
internal sealed class DecorationRenderer : IBackgroundRenderer
{
    private const double HatchSpacing = 7;

    public EditorSide Side { get; set; } = EditorSide.Empty;

    public ToneBrushes Brushes { get; set; } = ToneBrushes.Empty;

    public int CurrentGroup { get; set; } = -1;

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        var rowHeight = textView.DefaultLineHeight;
        var width = textView.Bounds.Width;
        var layout = Side.Layout;
        var hatch = new Pen(Brushes.Hatch, 1);
        foreach (var visualLine in textView.VisualLines)
        {
            var documentLine = visualLine.FirstDocumentLine;
            var line = documentLine.LineNumber - 1;
            var top = visualLine.VisualTop - textView.VerticalOffset;
            var above = layout.SpacerAbove(line);
            var below = layout.SpacerBelow(line);
            var textTop = top + above * rowHeight;
            if (above > 0)
            {
                Hatch(drawingContext, hatch, new Rect(0, top, width, above * rowHeight), top);
            }

            if (below > 0)
            {
                Hatch(drawingContext, hatch, new Rect(0, textTop + rowHeight, width, below * rowHeight), top);
            }

            var tone = Side.ToneAt(line);
            if (Brushes.Line(tone) is not { } lineBrush)
            {
                continue;
            }

            drawingContext.FillRectangle(lineBrush, new Rect(0, textTop, width, rowHeight));
            if (Brushes.Strong(tone) is { } strong && !ReferenceEquals(strong, lineBrush))
            {
                foreach (var span in Side.InlineAt(line))
                {
                    var start = Math.Clamp(span.Start, 0, documentLine.Length);
                    var end = Math.Clamp(span.Start + span.Length, start, documentLine.Length);
                    var segment = new TextSegment { StartOffset = documentLine.Offset + start, Length = end - start };
                    foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                    {
                        var spanWidth = end == start ? 2 : Math.Max(2, rect.Width);
                        drawingContext.FillRectangle(strong, new Rect(rect.X, textTop, spanWidth, rowHeight));
                    }
                }
            }

            if (CurrentGroup >= 0 && Side.GroupAt(line) == CurrentGroup)
            {
                drawingContext.FillRectangle(Brushes.Accent, new Rect(0, textTop, 2, rowHeight));
            }
        }
    }

    private static void Hatch(DrawingContext context, Pen pen, Rect area, double phaseTop)
    {
        using (context.PushClip(area))
        {
            // Phase from the line top keeps stripes still while the view scrolls.
            var offset = (area.Top - phaseTop) % HatchSpacing;
            for (var x = area.Left - area.Height - offset; x < area.Right; x += HatchSpacing)
            {
                context.DrawLine(pen, new Point(x, area.Bottom), new Point(x + area.Height, area.Top));
            }
        }
    }
}
