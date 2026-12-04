using System.Globalization;
using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>Line numbers plus a <c>+</c>/<c>-</c> (diff) or coloured bar (merge) marker for changed lines.</summary>
internal sealed class GutterMargin : AbstractMargin
{
    private const double MarkerWidth = 16;
    private int _digits = 2;

    public EditorSide Side { get; set; } = EditorSide.Empty;

    public ToneBrushes Brushes { get; set; } = ToneBrushes.Empty;

    public FontFamily FontFamily { get; set; } = FontFamily.Default;

    public double FontSize { get; set; } = 13;

    protected override Size MeasureOverride(Size availableSize)
    {
        _digits = Math.Max(2, (Document?.LineCount ?? 1).ToString(CultureInfo.InvariantCulture).Length);
        return new Size(Text(new string('9', _digits), Brushes.LineNumber).Width + MarkerWidth + 8, 0);
    }

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }

        InvalidateVisual();
    }

    protected override void OnDocumentChanged(AvaloniaEdit.Document.TextDocument? oldDocument, AvaloniaEdit.Document.TextDocument? newDocument)
    {
        if (oldDocument is not null)
        {
            oldDocument.LineCountChanged -= OnLineCountChanged;
        }

        base.OnDocumentChanged(oldDocument, newDocument);
        if (newDocument is not null)
        {
            newDocument.LineCountChanged += OnLineCountChanged;
        }

        InvalidateMeasure();
    }

    public override void Render(DrawingContext drawingContext)
    {
        var textView = TextView;
        if (textView is null || !textView.VisualLinesValid)
        {
            return;
        }

        var rowHeight = textView.DefaultLineHeight;
        var width = Bounds.Width;
        var numberRight = width - MarkerWidth;
        var caretLine = TextArea?.Caret.Line ?? 0;
        foreach (var visualLine in textView.VisualLines)
        {
            var line = visualLine.FirstDocumentLine.LineNumber - 1;
            var textTop = visualLine.VisualTop - textView.VerticalOffset + Side.Layout.SpacerAbove(line) * rowHeight;
            var tone = Side.ToneAt(line);
            if (Brushes.Line(tone) is { } lineBrush)
            {
                drawingContext.FillRectangle(lineBrush, new Rect(0, textTop, width, rowHeight));
            }

            var numberBrush = line + 1 == caretLine ? Brushes.LineNumberCurrent : Brushes.LineNumber;
            var number = Text((line + 1).ToString(CultureInfo.CurrentCulture), numberBrush);
            drawingContext.DrawText(number, new Point(numberRight - number.Width, textTop + (rowHeight - number.Height) / 2));

            if (Brushes.Marker(tone) is not { } marker)
            {
                continue;
            }

            if (tone is LineTone.Removed or LineTone.Inserted)
            {
                var sign = Text(tone == LineTone.Removed ? "-" : "+", marker);
                drawingContext.DrawText(sign, new Point(numberRight + (MarkerWidth - sign.Width) / 2, textTop + (rowHeight - sign.Height) / 2));
            }
            else
            {
                drawingContext.FillRectangle(marker, new Rect(width - 4, textTop, 3, rowHeight));
            }
        }
    }

    private void OnLineCountChanged(object? sender, EventArgs e) => InvalidateMeasure();

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    private FormattedText Text(string text, IBrush brush) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily), FontSize, brush);
}
