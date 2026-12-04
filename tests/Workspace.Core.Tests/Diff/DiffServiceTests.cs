using System.Diagnostics;
using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Diff;

public sealed class DiffServiceTests
{
    private readonly DiffService _service = new();

    [Fact]
    public void Compute_AlignsRows()
    {
        var model = _service.Compute(Text("a\nb\nc\nd\n"), Text("a\nX\nY\nc\nd\ne\n"));

        Assert.Equal([new Hunk(0, 1, 1, 1, 2), new Hunk(1, 4, 0, 5, 1)], model.Hunks);
        Assert.Equal(
        [
            new DiffRow(DiffLineKind.Unchanged, 1, "a", DiffLineKind.Unchanged, 1, "a", null),
            new DiffRow(DiffLineKind.Modified, 2, "b", DiffLineKind.Modified, 2, "X", 0),
            new DiffRow(DiffLineKind.Filler, null, "", DiffLineKind.Inserted, 3, "Y", 0),
            new DiffRow(DiffLineKind.Unchanged, 3, "c", DiffLineKind.Unchanged, 4, "c", null),
            new DiffRow(DiffLineKind.Unchanged, 4, "d", DiffLineKind.Unchanged, 5, "d", null),
            new DiffRow(DiffLineKind.Filler, null, "", DiffLineKind.Inserted, 6, "e", 1),
        ], model.Rows);
    }

    [Fact]
    public void Compute_RemovedMethod_KeepsTheUntouchedLineInsteadOfABlankOne()
    {
        var model = _service.Compute(
            Text("greet\n\nvoid Print()\n{\n}\n\nint Count;\n}\n"),
            Text("greet\n\nint Count;\n\nstring Shout;\n}\n"));

        var unchanged = model.Rows.Where(row => row.LeftKind == DiffLineKind.Unchanged).Select(row => row.LeftText).ToList();
        Assert.Contains("int Count;", unchanged);
        Assert.DoesNotContain(model.Rows, row => row.LeftKind == DiffLineKind.Deleted && row.LeftText == "int Count;");
    }

    [Fact]
    public void Compute_IgnoreWhitespace_SkipsIndentOnlyChanges()
    {
        var model = _service.Compute(Text("a\n  b\nc\n"), Text("a\nb\nc\n"), ignoreWhitespace: true);

        Assert.Empty(model.Hunks);
    }

    [Fact]
    public void Compute_DeletedLines_FillerOnRight()
    {
        var model = _service.Compute(Text("a\nb\nc\n"), Text("a\n"));

        Assert.Equal([new Hunk(0, 1, 2, 1, 0)], model.Hunks);
        Assert.Equal([DiffLineKind.Unchanged, DiffLineKind.Deleted, DiffLineKind.Deleted], model.Rows.Select(r => r.LeftKind));
        Assert.All(model.Rows.Skip(1), r => Assert.Equal(DiffLineKind.Filler, r.RightKind));
    }

    [Fact]
    public void Compute_TerminatorOnlyChanges_AreNotHunks()
    {
        var model = _service.Compute(Text("a\r\nb\r\n"), Text("a\nb"));

        Assert.Empty(model.Hunks);
        Assert.Equal(2, model.Rows.Count);
    }

    [Fact]
    public void Compute_EmptyVersusLoneNewline()
    {
        var model = _service.Compute(Text(""), Text("\n"));

        Assert.Equal([new Hunk(0, 0, 0, 0, 1)], model.Hunks);
        Assert.Equal(new DiffRow(DiffLineKind.Filler, null, "", DiffLineKind.Inserted, 1, "", 0), Assert.Single(model.Rows));
    }

    [Fact]
    public void Compute_Identical_NoHunks()
    {
        var text = Text("same\nlines\n");

        var model = _service.Compute(text, text);

        Assert.Empty(model.Hunks);
        Assert.All(model.Rows, r => Assert.Null(r.HunkIndex));
    }

    [Fact]
    public void Compute_TwentyThousandLines_Under500Ms()
    {
#if DEBUG
        Assert.Skip("Release only.");
#endif
        var left = new StringBuilder();
        var right = new StringBuilder();
        for (var i = 0; i < 20_000; i++)
        {
            left.Append("line ").Append(i).Append('\n');
            right.Append(i % 50 == 0 ? "changed " : "line ").Append(i).Append('\n');
        }

        var leftText = Text(left.ToString());
        var rightText = Text(right.ToString());
        _service.Compute(leftText, rightText);

        var stopwatch = Stopwatch.StartNew();
        var model = _service.Compute(leftText, rightText);
        stopwatch.Stop();

        Assert.Equal(400, model.Hunks.Count);
        Assert.True(stopwatch.ElapsedMilliseconds < 500, $"Compute took {stopwatch.ElapsedMilliseconds} ms");
    }

    internal static DecodedText Text(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
