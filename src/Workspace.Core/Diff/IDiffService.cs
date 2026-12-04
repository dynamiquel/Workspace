using Workspace.Core.Text;

namespace Workspace.Core.Diff;

public interface IDiffService
{
    /// <summary>CPU-bound; call off the UI thread.</summary>
    DiffModel Compute(DecodedText left, DecodedText right);

    /// <summary>As <see cref="Compute(DecodedText, DecodedText)"/>; <paramref name="ignoreWhitespace"/> ignores leading and trailing whitespace.</summary>
    DiffModel Compute(DecodedText left, DecodedText right, bool ignoreWhitespace);
}
