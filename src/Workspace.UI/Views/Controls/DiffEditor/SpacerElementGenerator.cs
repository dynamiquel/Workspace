using AvaloniaEdit.Rendering;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>Places <see cref="SpacerElement"/>s at the start (rows above) and end (rows below) of aligned lines.</summary>
internal sealed class SpacerElementGenerator : VisualLineElementGenerator
{
    public AlignedSide Layout { get; set; } = AlignedSide.Empty;

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.VisualLine.FirstDocumentLine;
        var index = line.LineNumber - 1;
        if (Layout.SpacerAbove(index) > 0 && startOffset <= line.Offset)
        {
            return line.Offset;
        }

        if (Layout.SpacerBelow(index) > 0 && startOffset <= line.EndOffset)
        {
            return line.EndOffset;
        }

        return -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var line = CurrentContext.VisualLine.FirstDocumentLine;
        var index = line.LineNumber - 1;
        var above = Layout.SpacerAbove(index);
        var below = Layout.SpacerBelow(index);
        var empty = line.Length == 0;
        if (above > 0 && offset == line.Offset)
        {
            return new SpacerElement(above, empty ? below : 0, handlesBorder: !empty);
        }

        if (below > 0 && offset == line.EndOffset)
        {
            return new SpacerElement(0, below, handlesBorder: !empty);
        }

        return null;
    }
}
