using DiffPlex;

namespace Workspace.Core.Diff;

/// <summary>Splits <c>\n</c>-terminated text into exactly one chunk per line (DiffPlex's own chunker also splits on <c>\r</c>).</summary>
internal sealed class LfLineChunker : IChunker
{
    public static readonly LfLineChunker Instance = new();

    public IReadOnlyList<string> Chunk(string text) => text.Length == 0 ? [] : text[..^1].Split('\n');
}
