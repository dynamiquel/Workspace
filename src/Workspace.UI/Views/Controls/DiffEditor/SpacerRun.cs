using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>A zero-width run whose ascent/descent make its text line taller by whole spacer rows.</summary>
internal sealed class SpacerRun(TextRunProperties properties, double baseline, double height) : DrawableTextRun
{
    public override TextRunProperties? Properties { get; } = properties;

    public override int Length => 1;

    public override double Baseline { get; } = baseline;

    public override Size Size { get; } = new(0, height);

    public override void Draw(DrawingContext drawingContext, Point origin)
    {
    }
}
