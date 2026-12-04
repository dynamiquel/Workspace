using System.Text;
using DiffPlex;
using Workspace.Core.Text;

namespace Workspace.Core.Diff;

/// <summary>
/// Classic diff3 merge. Changes are computed for base-&gt;theirs and base-&gt;yours, overlapping base regions are
/// combined, and a region changed differently on both sides becomes a conflict.
/// </summary>
public static class ThreeWayMerge
{
    public static MergeResult Merge(DecodedText @base, DecodedText theirs, DecodedText yours)
    {
        ArgumentNullException.ThrowIfNull(@base);
        ArgumentNullException.ThrowIfNull(theirs);
        ArgumentNullException.ThrowIfNull(yours);

        var theirsEdits = Edits(@base, theirs);
        var yoursEdits = Edits(@base, yours);
        var all = theirsEdits.Select(edit => (Edit: edit, Side: Side.Theirs))
            .Concat(yoursEdits.Select(edit => (Edit: edit, Side: Side.Yours)))
            .OrderBy(item => item.Edit.Start)
            .ThenBy(item => item.Edit.End)
            .ToList();

        var chunks = new List<MergeChunk>();
        var cursor = 0;
        var index = 0;
        while (index < all.Count)
        {
            var start = all[index].Edit.Start;
            var end = all[index].Edit.End;
            var regions = new List<(Edit Edit, Side Side)> { all[index] };
            index++;
            while (index < all.Count && Overlaps(start, end, all[index].Edit))
            {
                regions.Add(all[index]);
                end = Math.Max(end, all[index].Edit.End);
                index++;
            }

            if (start > cursor)
            {
                var unchanged = Contents(@base, cursor, start);
                chunks.Add(new MergeChunk(MergeChunkKind.Unchanged, unchanged, BaseLines: unchanged));
            }

            var hasTheirs = regions.Any(region => region.Side == Side.Theirs);
            var hasYours = regions.Any(region => region.Side == Side.Yours);
            var theirsRegion = regions.Where(region => region.Side == Side.Theirs).Select(region => region.Edit).ToList();
            var yoursRegion = regions.Where(region => region.Side == Side.Yours).Select(region => region.Edit).ToList();
            var baseLines = Contents(@base, start, end);

            if (hasTheirs && !hasYours)
            {
                chunks.Add(new MergeChunk(MergeChunkKind.TheirsOnly, Apply(theirsRegion, @base, start, end), BaseLines: baseLines));
            }
            else if (hasYours && !hasTheirs)
            {
                chunks.Add(new MergeChunk(MergeChunkKind.YoursOnly, Apply(yoursRegion, @base, start, end), BaseLines: baseLines));
            }
            else
            {
                var theirsLines = Apply(theirsRegion, @base, start, end);
                var yoursLines = Apply(yoursRegion, @base, start, end);
                chunks.Add(theirsLines.SequenceEqual(yoursLines, StringComparer.Ordinal)
                    ? new MergeChunk(MergeChunkKind.Both, theirsLines, BaseLines: baseLines)
                    : new MergeChunk(MergeChunkKind.Conflict, [], theirsLines, yoursLines, baseLines));
            }

            cursor = end;
        }

        if (cursor < @base.Lines.Count)
        {
            var unchanged = Contents(@base, cursor, @base.Lines.Count);
            chunks.Add(new MergeChunk(MergeChunkKind.Unchanged, unchanged, BaseLines: unchanged));
        }

        return new MergeResult(chunks);
    }

    /// <summary>Result with conflict markers for regions the caller has not decided yet.</summary>
    public static IReadOnlyList<string> LinesWithMarkers(MergeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var lines = new List<string>();
        foreach (var chunk in result.Chunks)
        {
            switch (chunk.Kind)
            {
                case MergeChunkKind.Unchanged:
                case MergeChunkKind.TheirsOnly:
                case MergeChunkKind.YoursOnly:
                case MergeChunkKind.Both:
                    lines.AddRange(chunk.Lines);
                    break;
                case MergeChunkKind.Conflict:
                    lines.Add("<<<<<<< YOURS");
                    lines.AddRange(chunk.YoursLines ?? []);
                    lines.Add("=======");
                    lines.AddRange(chunk.TheirsLines ?? []);
                    lines.Add(">>>>>>> THEIRS");
                    break;
            }
        }

        return lines;
    }

    private static bool Overlaps(int start, int end, Edit edit)
    {
        if (edit.Start < end)
        {
            return true;
        }

        // A pure insert at a region boundary touches it; two edits at the same point must be combined.
        return edit.Start == end && (end == start || edit.Count == 0);
    }

    private static List<Edit> Edits(DecodedText from, DecodedText to)
    {
        var result = Differ.Instance.CreateDiffs(
            Terminated(from), Terminated(to), ignoreWhiteSpace: false, ignoreCase: false, LfLineChunker.Instance);
        return
        [
            .. result.DiffBlocks.Select(block => new Edit(
                block.DeleteStartA,
                block.DeleteCountA,
                [.. to.Lines.Skip(block.InsertStartB).Take(block.InsertCountB).Select(line => line.Content)])),
        ];
    }

    private static List<string> Apply(IReadOnlyList<Edit> edits, DecodedText @base, int start, int end)
    {
        var lines = new List<string>();
        var cursor = start;
        foreach (var edit in edits.OrderBy(edit => edit.Start))
        {
            for (; cursor < edit.Start; cursor++)
            {
                lines.Add(@base.Lines[cursor].Content);
            }

            lines.AddRange(edit.Lines);
            cursor = edit.End;
        }

        for (; cursor < end; cursor++)
        {
            lines.Add(@base.Lines[cursor].Content);
        }

        return lines;
    }

    private static List<string> Contents(DecodedText text, int start, int end) =>
        [.. text.Lines.Skip(start).Take(end - start).Select(line => line.Content)];

    private static string Terminated(DecodedText text)
    {
        var builder = new StringBuilder();
        foreach (var line in text.Lines)
        {
            builder.Append(line.Content).Append('\n');
        }

        return builder.ToString();
    }

    private enum Side
    {
        Theirs,
        Yours,
    }

    private sealed record Edit(int Start, int Count, IReadOnlyList<string> Lines)
    {
        public int End => Start + Count;
    }
}
