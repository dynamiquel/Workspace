using System.Text;
using DiffPlex;
using Workspace.Core.Text;

namespace Workspace.Core.Diff;

/// <summary>Converts between <see cref="DecodedText"/> and the LF-only text an editor shows.</summary>
public static class TextEditMapper
{
    /// <summary>Line contents joined with LF, plus a trailing LF when the last line is terminated.</summary>
    public static string ToEditorText(DecodedText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder();
        foreach (var line in text.Lines)
        {
            builder.Append(line.Content);
            if (line.Terminator.Length > 0)
            {
                builder.Append('\n');
            }
        }

        return builder.ToString();
    }

    /// <summary>Lines the editor shows for <paramref name="text"/>: a terminated last line adds an empty one.</summary>
    public static int EditorLineCount(DecodedText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Lines.Count == 0 ? 1 : text.Lines.Count + (text.Lines[^1].Terminator.Length > 0 ? 1 : 0);
    }

    /// <summary>
    /// Replaces <paramref name="original"/>'s lines with <paramref name="edited"/>. Lines the edit did not touch keep
    /// their own terminators; new lines use <c>DominantNewline</c>. Encoding is kept.
    /// </summary>
    public static DecodedText Apply(DecodedText original, string edited)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(edited);

        var contents = SplitLines(edited, out var endsWithNewline);
        var kept = new string?[contents.Count];
        var originalContents = original.Lines.Select(line => line.Content).ToList();
        var result = Differ.Instance.CreateDiffs(
            Terminated(originalContents), Terminated(contents), ignoreWhiteSpace: false, ignoreCase: false,
            LfLineChunker.Instance);

        int a = 0, b = 0;
        foreach (var block in result.DiffBlocks)
        {
            for (; a < block.DeleteStartA && b < contents.Count; a++, b++)
            {
                kept[b] = original.Lines[a].Terminator;
            }

            a = block.DeleteStartA + block.DeleteCountA;
            b = block.InsertStartB + block.InsertCountB;
        }

        for (; a < original.Lines.Count && b < contents.Count; a++, b++)
        {
            kept[b] = original.Lines[a].Terminator;
        }

        var newline = original.DominantNewline;
        var lines = new List<TextLine>(contents.Count);
        for (var i = 0; i < contents.Count; i++)
        {
            var terminator = kept[i] is { Length: > 0 } own ? own : newline;
            if (i == contents.Count - 1 && !endsWithNewline)
            {
                terminator = "";
            }

            lines.Add(new TextLine(contents[i], terminator));
        }

        return original with { Lines = lines };
    }

    private static List<string> SplitLines(string text, out bool endsWithNewline)
    {
        var lines = new List<string>();
        var start = 0;
        endsWithNewline = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is not ('\r' or '\n'))
            {
                continue;
            }

            lines.Add(text[start..i]);
            if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                i++;
            }

            start = i + 1;
            endsWithNewline = start == text.Length;
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
            endsWithNewline = false;
        }

        return lines;
    }

    private static string Terminated(IEnumerable<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }
}
