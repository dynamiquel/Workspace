using System.Text;

namespace Workspace.Core.Text;

/// <summary>Byte-exact text decoding: <see cref="Encode"/> reproduces the input of an unmodified <see cref="Decode"/>.</summary>
public static class TextFileCodec
{
    private const int BinaryProbeLength = 8 * 1024;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] Utf16LEBom = [0xFF, 0xFE];
    private static readonly byte[] Utf16BEBom = [0xFE, 0xFF];

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding StrictUtf16LE = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly Encoding StrictUtf16BE = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);

    /// <summary>True when a NUL byte appears in the first 8 KB, unless the file starts with a UTF-16 BOM.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Utf16LEBom) || bytes.StartsWith(Utf16BEBom))
        {
            return false;
        }

        return bytes[..Math.Min(bytes.Length, BinaryProbeLength)].Contains((byte)0);
    }

    /// <summary>BOM selects UTF-8 or UTF-16; otherwise valid UTF-8; anything that fails strict decoding is Latin1.</summary>
    public static DecodedText Decode(ReadOnlySpan<byte> bytes)
    {
        var (kind, text) = DecodeString(bytes);
        var lines = SplitLines(text);
        return new DecodedText(lines, kind, DominantNewline(lines));
    }

    public static byte[] Encode(DecodedText text)
    {
        var builder = new StringBuilder();
        foreach (var line in text.Lines)
        {
            builder.Append(line.Content).Append(line.Terminator);
        }

        var content = builder.ToString();
        return text.Encoding switch
        {
            TextEncodingKind.Utf8 => StrictUtf8.GetBytes(content),
            TextEncodingKind.Utf8Bom => [.. Utf8Bom, .. StrictUtf8.GetBytes(content)],
            TextEncodingKind.Utf16LE => [.. Utf16LEBom, .. StrictUtf16LE.GetBytes(content)],
            TextEncodingKind.Utf16BE => [.. Utf16BEBom, .. StrictUtf16BE.GetBytes(content)],
            TextEncodingKind.Latin1 => Encoding.Latin1.GetBytes(content),
            _ => throw new ArgumentOutOfRangeException(nameof(text), text.Encoding, "Unknown encoding."),
        };
    }

    private static (TextEncodingKind Kind, string Text) DecodeString(ReadOnlySpan<byte> bytes)
    {
        var (kind, encoding, bomLength) =
            bytes.StartsWith(Utf8Bom) ? (TextEncodingKind.Utf8Bom, StrictUtf8, Utf8Bom.Length)
            : bytes.StartsWith(Utf16LEBom) ? (TextEncodingKind.Utf16LE, StrictUtf16LE, Utf16LEBom.Length)
            : bytes.StartsWith(Utf16BEBom) ? (TextEncodingKind.Utf16BE, StrictUtf16BE, Utf16BEBom.Length)
            : (TextEncodingKind.Utf8, StrictUtf8, 0);

        try
        {
            return (kind, encoding.GetString(bytes[bomLength..]));
        }
        catch (DecoderFallbackException)
        {
            // Latin1 maps every byte to one char, so even a damaged BOM file round-trips.
            return (TextEncodingKind.Latin1, Encoding.Latin1.GetString(bytes));
        }
    }

    private static List<TextLine> SplitLines(string text)
    {
        var lines = new List<TextLine>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is not ('\r' or '\n'))
            {
                continue;
            }

            var terminator = c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : c == '\r' ? "\r" : "\n";
            lines.Add(new TextLine(text[start..i], terminator));
            i += terminator.Length - 1;
            start = i + 1;
        }

        if (start < text.Length)
        {
            lines.Add(new TextLine(text[start..], ""));
        }

        return lines;
    }

    private static string DominantNewline(List<TextLine> lines)
    {
        var platform = OperatingSystem.IsWindows() ? "\r\n" : "\n";
        var counts = lines.Where(line => line.Terminator.Length > 0).CountBy(line => line.Terminator).ToDictionary();
        if (counts.Count == 0)
        {
            return platform;
        }

        var max = counts.Values.Max();
        string[] tieOrder = [platform, "\n", "\r\n", "\r"];
        return tieOrder.First(newline => counts.GetValueOrDefault(newline) == max);
    }
}
