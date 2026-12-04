namespace Workspace.ViewModels.Documents;

/// <summary>
/// Spacer rows that line one editor up with its neighbours (like VS Code view zones). Rows are line-height units;
/// a line's block is its spacer rows above, its text row, then its spacer rows below.
/// </summary>
public sealed class AlignedSide
{
    private readonly int[] _lines;
    private readonly int[] _above;
    private readonly int[] _below;
    private readonly int[] _rowsBefore;

    public AlignedSide(int lineCount, IReadOnlyDictionary<int, (int Above, int Below)> spacers)
    {
        ArgumentNullException.ThrowIfNull(spacers);
        LineCount = Math.Max(1, lineCount);
        var entries = spacers
            .Where(pair => pair.Key >= 0 && pair.Key < LineCount && (pair.Value.Above > 0 || pair.Value.Below > 0))
            .OrderBy(pair => pair.Key)
            .ToList();
        _lines = new int[entries.Count];
        _above = new int[entries.Count];
        _below = new int[entries.Count];
        _rowsBefore = new int[entries.Count + 1];
        for (var i = 0; i < entries.Count; i++)
        {
            _lines[i] = entries[i].Key;
            _above[i] = Math.Max(0, entries[i].Value.Above);
            _below[i] = Math.Max(0, entries[i].Value.Below);
            _rowsBefore[i + 1] = _rowsBefore[i] + _above[i] + _below[i];
        }

        TotalRows = LineCount + _rowsBefore[^1];
    }

    public static AlignedSide Empty { get; } = new(1, new Dictionary<int, (int, int)>());

    /// <summary>Lines in the editor document (at least one).</summary>
    public int LineCount { get; }

    public int TotalRows { get; }

    /// <summary>0-based lines that carry spacer rows, ascending.</summary>
    public IReadOnlyList<int> SpacerLines => _lines;

    public int SpacerAbove(int line) => Array.BinarySearch(_lines, line) is var index and >= 0 ? _above[index] : 0;

    public int SpacerBelow(int line) => Array.BinarySearch(_lines, line) is var index and >= 0 ? _below[index] : 0;

    public int BlockRows(int line) => 1 + SpacerAbove(line) + SpacerBelow(line);

    /// <summary>First row of the line's block (its first spacer row above, or its text row).</summary>
    public int BlockStartRow(int line)
    {
        line = Math.Clamp(line, 0, LineCount);
        return line + _rowsBefore[LowerBound(line)];
    }

    public int TextRow(int line) => BlockStartRow(line) + SpacerAbove(line);

    /// <summary>The line whose block contains <paramref name="row"/>, clamped to the document.</summary>
    public int LineAtRow(double row)
    {
        if (row <= 0)
        {
            return 0;
        }

        int low = 0, high = LineCount - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (BlockStartRow(mid) <= row)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return low;
    }

    private int LowerBound(int line)
    {
        int low = 0, high = _lines.Length;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_lines[mid] < line)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }
}
