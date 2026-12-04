namespace Workspace.ViewModels.Documents;

/// <summary>
/// Builds an <see cref="AlignedSide"/> from consecutive blocks. Each block has its own lines, optional header rows
/// above them and a total row height; missing rows become spacers so every side's blocks start on the same row.
/// </summary>
public sealed class AlignedSideBuilder
{
    private readonly Dictionary<int, (int Above, int Below)> _spacers = [];
    private int _line;
    private int _pendingAbove;

    /// <summary>The next document line (0-based) the builder will place.</summary>
    public int Line => _line;

    public void AddBlock(int lineCount, int headerRows, int totalRows)
    {
        if (lineCount > 0)
        {
            AddAbove(_line, _pendingAbove + headerRows);
            _pendingAbove = 0;
            AddBelow(_line + lineCount - 1, totalRows - headerRows - lineCount);
            _line += lineCount;
        }
        else if (_line > 0)
        {
            AddBelow(_line - 1, totalRows);
        }
        else
        {
            _pendingAbove += totalRows;
        }
    }

    /// <summary>A single filler row at the current position (used for diff rows that only exist on the other side).</summary>
    public void AddFillerRow() => AddBlock(0, 0, 1);

    public void AddLine() => AddBlock(1, 0, 1);

    public AlignedSide Build(int editorLineCount)
    {
        if (_pendingAbove > 0)
        {
            AddAbove(0, _pendingAbove);
            _pendingAbove = 0;
        }

        return new AlignedSide(editorLineCount, _spacers);
    }

    private void AddAbove(int line, int rows)
    {
        if (rows > 0)
        {
            var current = _spacers.GetValueOrDefault(line);
            _spacers[line] = (current.Above + rows, current.Below);
        }
    }

    private void AddBelow(int line, int rows)
    {
        if (rows > 0)
        {
            var current = _spacers.GetValueOrDefault(line);
            _spacers[line] = (current.Above, current.Below + rows);
        }
    }
}
