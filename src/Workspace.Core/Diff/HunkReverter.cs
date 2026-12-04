using Workspace.Core.Text;

namespace Workspace.Core.Diff;

public static class HunkReverter
{
    /// <summary>
    /// Returns <paramref name="right"/> with <paramref name="hunk"/> replaced by the left side's lines. Untouched
    /// lines keep their terminators; restored left lines use <c>right.DominantNewline</c>.
    /// </summary>
    public static DecodedText Revert(DecodedText left, DecodedText right, Hunk hunk)
    {
        if (hunk.LeftStart + hunk.LeftCount > left.Lines.Count || hunk.RightStart + hunk.RightCount > right.Lines.Count)
        {
            throw new ArgumentException("Hunk does not belong to these texts.", nameof(hunk));
        }

        var newline = right.DominantNewline;
        var lines = new List<TextLine>(right.Lines.Count - hunk.RightCount + hunk.LeftCount);
        lines.AddRange(right.Lines.Take(hunk.RightStart));
        lines.AddRange(left.Lines.Skip(hunk.LeftStart).Take(hunk.LeftCount).Select(line => line with { Terminator = newline }));
        lines.AddRange(right.Lines.Skip(hunk.RightStart + hunk.RightCount));

        // A hunk at the end of both files also decides whether the file ends with a newline.
        if (lines.Count > 0 && left.Lines.Count > 0
            && hunk.LeftStart + hunk.LeftCount == left.Lines.Count && hunk.RightStart + hunk.RightCount == right.Lines.Count)
        {
            var leftEndsBare = left.Lines[^1].Terminator.Length == 0;
            var last = lines[^1];
            lines[^1] = last with { Terminator = leftEndsBare ? "" : last.Terminator.Length == 0 ? newline : last.Terminator };
        }

        // Only the last line may lack a terminator, or two lines would merge.
        for (var i = 0; i < lines.Count - 1; i++)
        {
            if (lines[i].Terminator.Length == 0)
            {
                lines[i] = lines[i] with { Terminator = newline };
            }
        }

        return right with { Lines = lines };
    }
}
