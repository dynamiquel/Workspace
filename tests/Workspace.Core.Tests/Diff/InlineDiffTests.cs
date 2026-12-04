using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Diff;

public sealed class InlineDiffTests
{
    [Fact]
    public void Compute_HighlightsOnlyTheChangedWords()
    {
        var left = Text("var total = price * count;\n");
        var right = Text("var total = cost * count;\n");
        var hunks = new DiffService().Compute(left, right).Hunks;

        var changes = InlineDiff.Compute(left, right, hunks);

        Assert.Equal([new InlineRange(0, "var total = ".Length, "price".Length)], changes.Left);
        Assert.Equal([new InlineRange(0, "var total = ".Length, "cost".Length)], changes.Right);
    }

    [Fact]
    public void Compute_PureInsertion_HasNoWordHighlights()
    {
        var left = Text("a\n");
        var right = Text("a\nb\n");

        var changes = InlineDiff.Compute(left, right, new DiffService().Compute(left, right).Hunks);

        Assert.Empty(changes.Left);
        Assert.Empty(changes.Right);
    }

    [Fact]
    public void Compute_MultiLineHunk_MapsRangesToTheirLines()
    {
        var left = Text("x\nfirst = 1;\nsecond = 2;\n");
        var right = Text("x\nfirst = 10;\nsecond = 20;\n");

        var changes = InlineDiff.Compute(left, right, new DiffService().Compute(left, right).Hunks);

        Assert.Equal([new InlineRange(1, "first = ".Length, 1), new InlineRange(2, "second = ".Length, 1)], changes.Left);
        Assert.Equal([new InlineRange(1, "first = ".Length, 2), new InlineRange(2, "second = ".Length, 2)], changes.Right);
    }

    private static DecodedText Text(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
