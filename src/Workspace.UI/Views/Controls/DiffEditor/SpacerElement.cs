using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>
/// Adds <see cref="Above"/> empty rows before a line's text and <see cref="Below"/> after it without touching the
/// document, so copy, search and editing only ever see real text.
/// </summary>
internal sealed class SpacerElement : VisualLineElement
{
    private readonly bool _handlesBorder;

    public SpacerElement(int above, int below, bool handlesBorder)
        : base(1, 0)
    {
        Above = above;
        Below = below;
        _handlesBorder = handlesBorder;
    }

    public int Above { get; }

    public int Below { get; }

    // Without this the caret gets a second, invisible stop at the same offset on non-empty lines.
    public override bool HandlesLineBorders => _handlesBorder;

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context)
    {
        var view = context.TextView;
        var properties = TextRunProperties;
        var metrics = properties.Typeface.GlyphTypeface.Metrics;
        var scale = properties.FontRenderingEmSize / metrics.DesignEmHeight;
        var ascent = -metrics.Ascent * scale;
        var descent = metrics.Descent * scale;
        var lineHeight = view.DefaultLineHeight;
        var textHeight = lineHeight / Math.Max(1, view.Options.LineHeightFactor);

        // A taller line loses the editor's centring pad and keeps the font's line gap, so both are folded in here.
        var pad = (lineHeight - textHeight) / 2;
        var gap = textHeight - ascent - descent;
        var baseline = Above * lineHeight + pad + ascent;
        var height = (Above + 1 + Below) * lineHeight - gap;
        return new SpacerRun(properties, baseline, height);
    }

    public override int GetNextCaretPosition(int visualColumn, AvaloniaEdit.Document.LogicalDirection direction, CaretPositioningMode mode) => -1;

    public override bool IsWhitespace(int visualColumn) => true;
}
