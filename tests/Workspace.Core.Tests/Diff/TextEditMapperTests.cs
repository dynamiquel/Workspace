using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Diff;

public sealed class TextEditMapperTests
{
    [Theory]
    [InlineData("a\r\nb\r\n", "a\nb\n", 3)]
    [InlineData("a\nb", "a\nb", 2)]
    [InlineData("", "", 1)]
    public void ToEditorText_UsesLfAndKeepsTheFinalNewline(string file, string editor, int lines)
    {
        var text = Text(file);

        Assert.Equal(editor, TextEditMapper.ToEditorText(text));
        Assert.Equal(lines, TextEditMapper.EditorLineCount(text));
    }

    [Fact]
    public void Apply_KeepsTerminatorsOfUnchangedLinesAndUsesTheDominantOneForNewLines()
    {
        var original = Text("one\r\ntwo\nthree\r\n");

        var edited = TextEditMapper.Apply(original, "one\ninserted\ntwo\nthree\n");

        Assert.Equal("one\r\ninserted\r\ntwo\nthree\r\n", Encoding.UTF8.GetString(TextFileCodec.Encode(edited)));
    }

    [Fact]
    public void Apply_RemovedFinalNewline_IsKept()
    {
        var edited = TextEditMapper.Apply(Text("a\nb\n"), "a\nb");

        Assert.Equal("a\nb", Encoding.UTF8.GetString(TextFileCodec.Encode(edited)));
    }

    private static DecodedText Text(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
