using DiffPlex;

namespace Workspace.Core.Diff;

/// <summary>Splits text into identifier runs, whitespace runs and single other characters; joining the chunks gives the text back.</summary>
internal sealed class TokenChunker : IChunker
{
    public static readonly TokenChunker Instance = new();

    public IReadOnlyList<string> Chunk(string text)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var j = i + 1;
            if (IsWord(c))
            {
                while (j < text.Length && IsWord(text[j]))
                {
                    j++;
                }
            }
            else if (c is ' ' or '\t')
            {
                while (j < text.Length && text[j] is ' ' or '\t')
                {
                    j++;
                }
            }

            tokens.Add(text[i..j]);
            i = j;
        }

        return tokens;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
}
