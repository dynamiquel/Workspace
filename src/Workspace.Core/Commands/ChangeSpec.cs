using System.Text;
using Workspace.Core.Backend;

namespace Workspace.Core.Commands;

/// <summary>
/// Raw text form of a change spec. Only the Description block is ever rewritten; every other byte,
/// including the <c>Files:</c> block, is kept as returned by <c>change -o</c>.
/// </summary>
public sealed class ChangeSpec
{
    private const string DescriptionField = "Description:";

    private readonly string _text;
    private readonly int _descriptionStart;
    private readonly int _descriptionEnd;
    private readonly string _newline;

    private ChangeSpec(string text, int descriptionStart, int descriptionEnd, string newline)
    {
        _text = text;
        _descriptionStart = descriptionStart;
        _descriptionEnd = descriptionEnd;
        _newline = newline;
    }

    /// <summary>Description lines without their leading TAB, joined with <c>\n</c>, trailing blank lines removed.</summary>
    public string Description
    {
        get
        {
            var lines = Lines(_text, _descriptionStart, _descriptionEnd).Select(line => _text[(line.Start + 1)..line.ContentEnd]);
            return string.Join('\n', lines).TrimEnd();
        }
    }

    public static ChangeSpec Parse(string raw)
    {
        var newline = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int? start = null;
        var end = raw.Length;
        foreach (var line in Lines(raw, 0, raw.Length))
        {
            if (start is null)
            {
                if (raw.AsSpan(line.Start, line.ContentEnd - line.Start).SequenceEqual(DescriptionField))
                {
                    start = line.End;
                }
            }
            else if (line.ContentEnd == line.Start || raw[line.Start] != '\t')
            {
                end = line.Start;
                break;
            }
        }

        return start is { } s
            ? new ChangeSpec(raw, s, Math.Max(s, end), newline)
            : throw new P4Exception(P4ErrorKind.ParseError, "Change spec has no 'Description:' field.");
    }

    /// <summary>
    /// A spec for <c>change -i</c> that creates a new changelist. It has no <c>Files:</c> field, which would
    /// move the default changelist's files into the new one.
    /// </summary>
    public static ChangeSpec NewSpec(string client, string user, string description) =>
        Parse($"Change:\tnew\nClient:\t{client}\nUser:\t{user}\nStatus:\tnew\n{DescriptionField}\n{FormatDescription(description, "\n")}");

    public ChangeSpec WithDescription(string description)
    {
        var block = FormatDescription(description, _newline);
        var prefix = _text[.._descriptionStart];
        // A Description: line at EOF has no terminator to end it.
        if (_descriptionStart == _text.Length && !prefix.EndsWith('\n'))
        {
            prefix += _newline;
        }

        var text = prefix + block + _text[_descriptionEnd..];
        return new ChangeSpec(text, prefix.Length, prefix.Length + block.Length, _newline);
    }

    public string ToText() => _text;

    public override string ToString() => _text;

    /// <summary>Every line gets a TAB, blank lines included; p4 ends the field at the first line without one.</summary>
    private static string FormatDescription(string description, string newline)
    {
        var normalized = description.ReplaceLineEndings("\n").TrimEnd('\n');
        var builder = new StringBuilder();
        foreach (var line in normalized.Split('\n'))
        {
            builder.Append('\t').Append(line).Append(newline);
        }

        return builder.ToString();
    }

    private static IEnumerable<(int Start, int ContentEnd, int End)> Lines(string text, int from, int to)
    {
        var start = from;
        while (start < to)
        {
            var newline = text.IndexOf('\n', start, to - start);
            var end = newline < 0 ? to : newline + 1;
            var contentEnd = newline < 0 ? to : newline;
            if (contentEnd > start && text[contentEnd - 1] == '\r')
            {
                contentEnd--;
            }

            yield return (start, contentEnd, end);
            start = end;
        }
    }
}
