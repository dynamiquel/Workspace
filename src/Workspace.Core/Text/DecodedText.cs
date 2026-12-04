namespace Workspace.Core.Text;

/// <summary>A text file split into lines, each keeping its exact terminator. An empty file has no lines.</summary>
public sealed record DecodedText(IReadOnlyList<TextLine> Lines, TextEncodingKind Encoding, string DominantNewline)
{
    /// <summary>Line contents joined with <c>\n</c>, for display. Computed on each call.</summary>
    // Not cached: a cache field would survive 'with' expressions and go stale.
    public string JoinedLf => string.Join('\n', Lines.Select(line => line.Content));
}
