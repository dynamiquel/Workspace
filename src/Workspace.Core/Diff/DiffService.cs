using System.Text;
using DiffPlex;
using Workspace.Core.Text;
using Workspace.Core.Util;

namespace Workspace.Core.Diff;

/// <summary>Line diff via DiffPlex, aligned into side-by-side rows.</summary>
public sealed class DiffService : IDiffService
{
    public DiffModel Compute(DecodedText left, DecodedText right) => Compute(left, right, ignoreWhitespace: false);

    public DiffModel Compute(DecodedText left, DecodedText right, bool ignoreWhitespace)
    {
        UiThreadGuard.AssertNotUiThread();

        var blocks = ComputeBlocks(Contents(left), Contents(right), ignoreWhitespace);
        var hunks = new List<Hunk>(blocks.Count);
        var rows = new List<DiffRow>(Math.Max(left.Lines.Count, right.Lines.Count));
        int l = 0, r = 0;
        foreach (var block in blocks)
        {
            AddUnchanged(rows, left, right, ref l, ref r, block.DeleteStartA);

            var index = hunks.Count;
            hunks.Add(new Hunk(index, block.DeleteStartA, block.DeleteCountA, block.InsertStartB, block.InsertCountB));

            var paired = Math.Min(block.DeleteCountA, block.InsertCountB);
            for (var i = 0; i < paired; i++, l++, r++)
            {
                rows.Add(new DiffRow(DiffLineKind.Modified, l + 1, left.Lines[l].Content,
                                     DiffLineKind.Modified, r + 1, right.Lines[r].Content, index));
            }

            for (var i = paired; i < block.DeleteCountA; i++, l++)
            {
                rows.Add(new DiffRow(DiffLineKind.Deleted, l + 1, left.Lines[l].Content, DiffLineKind.Filler, null, "", index));
            }

            for (var i = paired; i < block.InsertCountB; i++, r++)
            {
                rows.Add(new DiffRow(DiffLineKind.Filler, null, "", DiffLineKind.Inserted, r + 1, right.Lines[r].Content, index));
            }
        }

        AddUnchanged(rows, left, right, ref l, ref r, left.Lines.Count);
        return new DiffModel(rows, hunks);
    }

    private static void AddUnchanged(List<DiffRow> rows, DecodedText left, DecodedText right, ref int l, ref int r, int leftEnd)
    {
        for (; l < leftEnd; l++, r++)
        {
            rows.Add(new DiffRow(DiffLineKind.Unchanged, l + 1, left.Lines[l].Content,
                                 DiffLineKind.Unchanged, r + 1, right.Lines[r].Content, null));
        }
    }

    /// <summary>
    /// Changed blocks, matching non-blank lines first and only then diffing the gaps between them. Plain LCS happily
    /// pairs blank lines instead of real code on ties, which splits an untouched line into a remove and an add.
    /// </summary>
    private static List<Block> ComputeBlocks(IReadOnlyList<string> left, IReadOnlyList<string> right, bool ignoreWhitespace)
    {
        var leftAnchors = NonBlank(left);
        var rightAnchors = NonBlank(right);
        var anchors = new List<(int Left, int Right)>();
        var anchorBlocks = Diff(leftAnchors.Select(index => left[index]).ToList(), rightAnchors.Select(index => right[index]).ToList(), ignoreWhitespace);
        int a = 0, b = 0;
        foreach (var block in anchorBlocks.Append(new Block(leftAnchors.Count, 0, rightAnchors.Count, 0)))
        {
            for (; a < block.DeleteStartA; a++, b++)
            {
                anchors.Add((leftAnchors[a], rightAnchors[b]));
            }

            a += block.DeleteCountA;
            b += block.InsertCountB;
        }

        var blocks = new List<Block>();
        int leftStart = 0, rightStart = 0;
        foreach (var (leftAnchor, rightAnchor) in anchors.Append((left.Count, right.Count)))
        {
            var leftGap = Slice(left, leftStart, leftAnchor);
            var rightGap = Slice(right, rightStart, rightAnchor);
            foreach (var block in Diff(leftGap, rightGap, ignoreWhitespace))
            {
                blocks.Add(block with { DeleteStartA = block.DeleteStartA + leftStart, InsertStartB = block.InsertStartB + rightStart });
            }

            leftStart = leftAnchor + 1;
            rightStart = rightAnchor + 1;
        }

        return blocks;
    }

    private static List<Block> Diff(IReadOnlyList<string> left, IReadOnlyList<string> right, bool ignoreWhitespace)
    {
        if (left.Count == 0 && right.Count == 0)
        {
            return [];
        }

        if (left.Count == 0 || right.Count == 0)
        {
            return [new Block(0, left.Count, 0, right.Count)];
        }

        // Every line gets a trailing \n so an empty line still counts as a line.
        var result = Differ.Instance.CreateDiffs(Terminated(left), Terminated(right), ignoreWhitespace, ignoreCase: false, LfLineChunker.Instance);
        return result.DiffBlocks.Select(block => new Block(block.DeleteStartA, block.DeleteCountA, block.InsertStartB, block.InsertCountB)).ToList();
    }

    private static List<int> NonBlank(IReadOnlyList<string> lines)
    {
        var indexes = new List<int>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            if (!string.IsNullOrWhiteSpace(lines[index]))
            {
                indexes.Add(index);
            }
        }

        return indexes;
    }

    private static List<string> Slice(IReadOnlyList<string> lines, int start, int end)
    {
        var slice = new List<string>(Math.Max(0, end - start));
        for (var index = start; index < end; index++)
        {
            slice.Add(lines[index]);
        }

        return slice;
    }

    private static List<string> Contents(DecodedText text) => text.Lines.Select(line => line.Content).ToList();

    private static string Terminated(IReadOnlyList<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    private readonly record struct Block(int DeleteStartA, int DeleteCountA, int InsertStartB, int InsertCountB);
}
