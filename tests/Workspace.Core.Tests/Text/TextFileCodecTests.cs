using System.Text;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Text;

public sealed class TextFileCodecTests
{
    [Fact]
    public void Decode_Encode_RoundTrip_Crlf()
    {
        var decoded = AssertRoundTrip("one\r\ntwo\r\n"u8, TextEncodingKind.Utf8);

        Assert.Equal([new TextLine("one", "\r\n"), new TextLine("two", "\r\n")], decoded.Lines);
        Assert.Equal("\r\n", decoded.DominantNewline);
        Assert.Equal("one\ntwo", decoded.JoinedLf);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Lf()
    {
        var decoded = AssertRoundTrip("one\ntwo\n"u8, TextEncodingKind.Utf8);

        Assert.Equal("\n", decoded.DominantNewline);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Mixed()
    {
        var decoded = AssertRoundTrip("a\r\nb\nc\rd\n\ne"u8, TextEncodingKind.Utf8);

        Assert.Equal(["\r\n", "\n", "\r", "\n", "\n", ""], decoded.Lines.Select(l => l.Terminator));
        Assert.Equal(["a", "b", "c", "d", "", "e"], decoded.Lines.Select(l => l.Content));
        Assert.Equal("\n", decoded.DominantNewline);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_NoTrailingNewline()
    {
        var decoded = AssertRoundTrip("first\nlast"u8, TextEncodingKind.Utf8);

        Assert.Equal(new TextLine("last", ""), decoded.Lines[^1]);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Empty()
    {
        var decoded = AssertRoundTrip([], TextEncodingKind.Utf8);

        Assert.Empty(decoded.Lines);
        Assert.Equal(OperatingSystem.IsWindows() ? "\r\n" : "\n", decoded.DominantNewline);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_LoneNewline()
    {
        var decoded = AssertRoundTrip("\n"u8, TextEncodingKind.Utf8);

        Assert.Equal([new TextLine("", "\n")], decoded.Lines);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Utf8Bom()
    {
        var decoded = AssertRoundTrip([0xEF, 0xBB, 0xBF, .. "h\u00e9llo\r\n"u8], TextEncodingKind.Utf8Bom);

        Assert.Equal("h\u00e9llo", decoded.Lines[0].Content);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Utf16LE()
    {
        var decoded = AssertRoundTrip([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("utf16 file\n\u20ac")], TextEncodingKind.Utf16LE);

        Assert.Equal(["utf16 file", "\u20ac"], decoded.Lines.Select(l => l.Content));
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Utf16BE()
    {
        var decoded = AssertRoundTrip([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("big\r\nendian\r\n")], TextEncodingKind.Utf16BE);

        Assert.Equal(["big", "endian"], decoded.Lines.Select(l => l.Content));
    }

    [Fact]
    public void Decode_Encode_RoundTrip_Latin1()
    {
        var decoded = AssertRoundTrip([.. "caf"u8, 0xE9, .. "\r\nna"u8, 0xEF, .. "ve"u8], TextEncodingKind.Latin1);

        Assert.Equal(["caf\u00e9", "na\u00efve"], decoded.Lines.Select(l => l.Content));
    }

    [Fact]
    public void Decode_Encode_RoundTrip_DamagedUtf16FallsBackToLatin1()
    {
        // Odd byte count after the BOM is not valid UTF-16.
        AssertRoundTrip([0xFF, 0xFE, 0x41, 0x00, 0x42], TextEncodingKind.Latin1);
    }

    [Fact]
    public void Decode_Encode_RoundTrip_AllByteValues()
    {
        var bytes = Enumerable.Range(0, 256).Select(b => (byte)b).ToArray();

        AssertRoundTrip(bytes, TextEncodingKind.Latin1);
    }

    [Fact]
    public void DominantNewline_MostFrequent()
    {
        Assert.Equal("\r\n", TextFileCodec.Decode("a\r\nb\r\nc\n"u8).DominantNewline);
        Assert.Equal("\r\n", TextFileCodec.Decode("a\r\nb\r\nc\r"u8).DominantNewline);
    }

    [Fact]
    public void DominantNewline_TiePrefersPlatform()
    {
        Assert.Equal(OperatingSystem.IsWindows() ? "\r\n" : "\n", TextFileCodec.Decode("a\r\nb\n"u8).DominantNewline);
        Assert.Equal("\r\n", TextFileCodec.Decode("a\r\nb\r"u8).DominantNewline);
    }

    [Fact]
    public void LooksBinary_NulByte() => Assert.True(TextFileCodec.LooksBinary([0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]));

    [Fact]
    public void LooksBinary_Text() => Assert.False(TextFileCodec.LooksBinary("plain text\r\n"u8));

    [Fact]
    public void LooksBinary_Empty() => Assert.False(TextFileCodec.LooksBinary([]));

    [Fact]
    public void LooksBinary_Utf16WithBom()
    {
        Assert.False(TextFileCodec.LooksBinary([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("text")]));
        Assert.False(TextFileCodec.LooksBinary([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("text")]));
    }

    [Fact]
    public void LooksBinary_NulAfterProbeWindow()
    {
        var bytes = new byte[9000];
        Array.Fill(bytes, (byte)'x');
        bytes[^1] = 0;

        Assert.False(TextFileCodec.LooksBinary(bytes));
    }

    private static DecodedText AssertRoundTrip(ReadOnlySpan<byte> bytes, TextEncodingKind expected)
    {
        var decoded = TextFileCodec.Decode(bytes);

        Assert.Equal(expected, decoded.Encoding);
        Assert.Equal(bytes.ToArray(), TextFileCodec.Encode(decoded));
        return decoded;
    }
}
