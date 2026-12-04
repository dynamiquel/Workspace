using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Diff;

public sealed class HunkReverterTests
{
    private const string Left = "header\nkeep 1\nold a\nold b\nkeep 2\nkeep 3\ngone\nkeep 4\ntail\n";
    private const string Right = "header\r\nkeep 1\r\nnew a\r\nkeep 2\r\nadded\r\nkeep 3\r\nkeep 4\r\ntail\r\nextra\r\n";

    private readonly DiffService _service = new();

    [Fact]
    public void Revert_EachHunk_ProducesLeft()
    {
        var left = Text(Left);
        var right = Text(Right);
        var hunks = _service.Compute(left, right).Hunks;
        Assert.True(hunks.Count >= 3);

        // Reverting from the last hunk keeps earlier hunk indexes valid.
        var result = hunks.Reverse().Aggregate(right, (text, hunk) => HunkReverter.Revert(left, text, hunk));

        Assert.Equal(left.Lines.Select(l => l.Content), result.Lines.Select(l => l.Content));
        Assert.Empty(_service.Compute(left, result).Hunks);
    }

    [Fact]
    public void Revert_FirstHunkRepeatedly_ProducesLeft()
    {
        var left = Text(Left);
        var current = Text(Right);
        for (var hunks = _service.Compute(left, current).Hunks; hunks.Count > 0; hunks = _service.Compute(left, current).Hunks)
        {
            current = HunkReverter.Revert(left, current, hunks[0]);
        }

        Assert.Equal(left.JoinedLf, current.JoinedLf);
    }

    [Fact]
    public void Revert_PreservesCrlfOnUntouchedLines()
    {
        var left = Text(Left);
        var right = Text(Right);
        var hunk = _service.Compute(left, right).Hunks[0];

        var bytes = TextFileCodec.Encode(HunkReverter.Revert(left, right, hunk));

        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("keep 1\r\nold a\r\nold b\r\nkeep 2\r\n", text);
        Assert.Equal(text.Count(c => c == '\n'), text.Split("\r\n").Length - 1);
        Assert.Equal(Right.Replace("new a\r\n", "old a\r\nold b\r\n"), text);
    }

    [Fact]
    public void Revert_OnlyTouchesTheHunk()
    {
        var left = Text(Left);
        var right = Text(Right);
        var hunk = _service.Compute(left, right).Hunks[0];

        var result = HunkReverter.Revert(left, right, hunk);

        Assert.Equal(right.Lines.Take(hunk.RightStart), result.Lines.Take(hunk.RightStart));
        Assert.Equal(right.Lines.Skip(hunk.RightStart + hunk.RightCount), result.Lines.Skip(hunk.RightStart + hunk.LeftCount));
        Assert.Equal(right.Encoding, result.Encoding);
        Assert.Equal(right.DominantNewline, result.DominantNewline);
    }

    [Fact]
    public void Revert_TrailingDeletion_RestoresMissingFinalNewline()
    {
        var left = Text("a\nb");
        var right = Text("a\nb\nc\n");

        var result = HunkReverter.Revert(left, right, Assert.Single(_service.Compute(left, right).Hunks));

        Assert.Equal("a\nb"u8.ToArray(), TextFileCodec.Encode(result));
    }

    [Fact]
    public void Revert_AppendAfterBareLastLine_AddsNewline()
    {
        var left = Text("x\na\nc\n");
        var right = Text("x\na");

        var result = HunkReverter.Revert(left, right, Assert.Single(_service.Compute(left, right).Hunks));

        Assert.Equal("x\na\nc\n"u8.ToArray(), TextFileCodec.Encode(result));
    }

    [Fact]
    public void Revert_ForeignHunk_Throws()
    {
        Assert.Throws<ArgumentException>(() => HunkReverter.Revert(Text("a\n"), Text("b\n"), new Hunk(0, 0, 5, 0, 1)));
    }

    private static DecodedText Text(string text) => DiffServiceTests.Text(text);
}
