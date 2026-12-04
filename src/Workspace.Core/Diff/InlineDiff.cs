using System.Text;
using DiffPlex;
using Workspace.Core.Text;

namespace Workspace.Core.Diff;

/// <summary>Word-level diff of each hunk that has lines on both sides, so the changed words can be highlighted.</summary>
public static class InlineDiff
{
    private const int MaxHunkLines = 500;
    private const int MaxHunkChars = 50_000;

    /// <summary>CPU-bound; call off the UI thread.</summary>
    public static InlineChanges Compute(DecodedText left, DecodedText right, IReadOnlyList<Hunk> hunks)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(hunks);

        var leftRanges = new List<InlineRange>();
        var rightRanges = new List<InlineRange>();
        foreach (var hunk in hunks)
        {
            if (hunk.LeftCount == 0 || hunk.RightCount == 0 || hunk.LeftCount + hunk.RightCount > MaxHunkLines
                || hunk.LeftStart + hunk.LeftCount > left.Lines.Count
                || hunk.RightStart + hunk.RightCount > right.Lines.Count)
            {
                continue;
            }

            var leftText = Join(left, hunk.LeftStart, hunk.LeftCount);
            var rightText = Join(right, hunk.RightStart, hunk.RightCount);
            if (leftText.Length + rightText.Length > MaxHunkChars)
            {
                continue;
            }

            var leftTokens = TokenChunker.Instance.Chunk(leftText);
            var rightTokens = TokenChunker.Instance.Chunk(rightText);
            var result = Differ.Instance.CreateDiffs(
                leftText, rightText, ignoreWhiteSpace: false, ignoreCase: false, TokenChunker.Instance);
            var leftOffsets = Offsets(leftTokens);
            var rightOffsets = Offsets(rightTokens);
            foreach (var block in result.DiffBlocks)
            {
                AddRanges(leftRanges, leftText, hunk.LeftStart,
                          leftOffsets[block.DeleteStartA], leftOffsets[block.DeleteStartA + block.DeleteCountA]);
                AddRanges(rightRanges, rightText, hunk.RightStart,
                          rightOffsets[block.InsertStartB], rightOffsets[block.InsertStartB + block.InsertCountB]);
            }
        }

        return new InlineChanges(leftRanges, rightRanges);
    }

    private static string Join(DecodedText text, int start, int count)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
            {
                builder.Append('\n');
            }

            builder.Append(text.Lines[start + i].Content);
        }

        return builder.ToString();
    }

    private static int[] Offsets(IReadOnlyList<string> tokens)
    {
        var offsets = new int[tokens.Count + 1];
        for (var i = 0; i < tokens.Count; i++)
        {
            offsets[i + 1] = offsets[i] + tokens[i].Length;
        }

        return offsets;
    }

    /// <summary>Splits [start, end) of the joined hunk text into per-line ranges, skipping the newlines.</summary>
    private static void AddRanges(List<InlineRange> ranges, string text, int firstLine, int start, int end)
    {
        if (end <= start)
        {
            return;
        }

        var line = firstLine;
        var lineStart = 0;
        for (var i = 0; i < start; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        var rangeStart = start;
        for (var i = start; i <= end; i++)
        {
            if (i < end && text[i] != '\n')
            {
                continue;
            }

            if (i > rangeStart)
            {
                ranges.Add(new InlineRange(line, rangeStart - lineStart, i - rangeStart));
            }

            if (i < end)
            {
                line++;
                lineStart = i + 1;
                rangeStart = i + 1;
            }
        }
    }
}
