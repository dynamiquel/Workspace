using Workspace.Core.Diff;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// Layout of the three merge panes. Incoming and current are aligned chunk by chunk (each change gets one header row
/// for its action bar plus padding to the taller side); the result gets a header row per change and no padding, and
/// scrolls against the top panes through the matching blocks.
/// </summary>
public sealed class MergePresentation
{
    private MergePresentation(EditorSide theirs, EditorSide yours, EditorSide result, IReadOnlyList<RowSpan> topBlocks, IReadOnlyList<RowSpan> resultBlocks)
    {
        Theirs = theirs;
        Yours = yours;
        Result = result;
        TopBlocks = topBlocks;
        ResultBlocks = resultBlocks;
    }

    public static MergePresentation Empty { get; } = new(EditorSide.Empty, EditorSide.Empty, EditorSide.Empty, [], []);

    public EditorSide Theirs { get; }

    public EditorSide Yours { get; }

    public EditorSide Result { get; }

    /// <summary>Rows each chunk spans in the incoming and current panes; a change's first row is its header.</summary>
    public IReadOnlyList<RowSpan> TopBlocks { get; }

    /// <summary>Rows each chunk spans in the result pane; a change's first row is its header.</summary>
    public IReadOnlyList<RowSpan> ResultBlocks { get; }

    /// <param name="chunks">The merge's chunks, in order.</param>
    /// <param name="states">Per chunk, the change's choice, or null for unchanged text.</param>
    /// <param name="resultCounts">Per chunk, how many result lines it currently covers.</param>
    public static MergePresentation Build(
        IReadOnlyList<MergeChunk> chunks,
        IReadOnlyList<MergeChunkViewModel?> states,
        IReadOnlyList<int> resultCounts,
        int theirsEditorLines,
        int yoursEditorLines,
        int resultEditorLines)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(resultCounts);
        var theirs = new AlignedSideBuilder();
        var yours = new AlignedSideBuilder();
        var result = new AlignedSideBuilder();
        var theirsTones = new LineTone[Math.Max(1, theirsEditorLines)];
        var yoursTones = new LineTone[Math.Max(1, yoursEditorLines)];
        var resultTones = new LineTone[Math.Max(1, resultEditorLines)];
        var theirsGroups = NewGroups(theirsTones.Length);
        var yoursGroups = NewGroups(yoursTones.Length);
        var resultGroups = NewGroups(resultTones.Length);
        var topBlocks = new List<RowSpan>(chunks.Count);
        var resultBlocks = new List<RowSpan>(chunks.Count);
        int topRow = 0, resultRow = 0;
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            var state = states[index];
            var header = state is null ? 0 : 1;
            var theirsCount = state?.TheirsLines.Count ?? chunk.Lines.Count;
            var yoursCount = state?.YoursLines.Count ?? chunk.Lines.Count;
            var resultCount = Math.Max(0, resultCounts[index]);
            var rows = header + Math.Max(theirsCount, yoursCount);

            if (state is not null)
            {
                Paint(theirsTones, theirsGroups, theirs.Line, theirsCount, state.HasTheirsChange ? LineTone.Incoming : LineTone.None, index);
                Paint(yoursTones, yoursGroups, yours.Line, yoursCount, state.HasYoursChange ? LineTone.Current : LineTone.None, index);
                Paint(resultTones, resultGroups, result.Line, resultCount, state.ResultTone, index);
            }

            theirs.AddBlock(theirsCount, header, rows);
            yours.AddBlock(yoursCount, header, rows);
            result.AddBlock(resultCount, header, header + resultCount);
            topBlocks.Add(new RowSpan(topRow, rows));
            resultBlocks.Add(new RowSpan(resultRow, header + resultCount));
            topRow += rows;
            resultRow += header + resultCount;
        }

        return new MergePresentation(
            new EditorSide(theirs.Build(theirsEditorLines), theirsTones, theirsGroups),
            new EditorSide(yours.Build(yoursEditorLines), yoursTones, yoursGroups),
            new EditorSide(result.Build(resultEditorLines), resultTones, resultGroups),
            topBlocks,
            resultBlocks);
    }

    /// <summary>Maps a top-pane row to the result pane (or back) through the chunk blocks.</summary>
    public static double MapRow(double row, IReadOnlyList<RowSpan> from, IReadOnlyList<RowSpan> to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Count == 0 || to.Count != from.Count)
        {
            return row;
        }

        for (var index = 0; index < from.Count; index++)
        {
            var source = from[index];
            if (row < source.End)
            {
                var target = to[index];
                var fraction = source.Count == 0 ? 0 : Math.Clamp((row - source.Start) / source.Count, 0, 1);
                return target.Start + fraction * target.Count;
            }
        }

        return to[^1].End + (row - from[^1].End);
    }

    private static int[] NewGroups(int length)
    {
        var groups = new int[length];
        Array.Fill(groups, -1);
        return groups;
    }

    private static void Paint(LineTone[] tones, int[] groups, int start, int count, LineTone tone, int group)
    {
        for (var line = start; line < start + count && line < tones.Length; line++)
        {
            tones[line] = tone;
            groups[line] = group;
        }
    }
}
