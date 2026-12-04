using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Options;
using Workspace.Core.Settings;
using Workspace.Core.Text;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// Read-only code content for the code view control: decoded text, a TextMate language id,
/// and the metadata card shown for binary and oversize files. Decoding runs off the UI thread.
/// </summary>
public sealed partial class CodeViewModel : ViewModelBase
{
    /// <summary>Files larger than this are not decoded; the metadata card is shown instead.</summary>
    public const long MaxTextFileBytes = 5 * 1024 * 1024;

    private static readonly string[] BinaryTypePrefixes = ["binary", "ubinary", "apple", "resource"];

    private readonly IOptionsMonitor<P4Options> _options;

    /// <param name="fileName">When known up front, the TextMate language is ready before the bytes arrive.</param>
    public CodeViewModel(IOptionsMonitor<P4Options> options, string? fileName = null)
    {
        _options = options;
        if (!string.IsNullOrEmpty(fileName))
        {
            LanguageId = GetLanguageId(fileName);
        }
    }

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    [ObservableProperty]
    public partial string LanguageId { get; private set; } = "plaintext";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMetadata), nameof(ShowText))]
    public partial bool IsBinary { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMetadata), nameof(ShowText))]
    public partial bool IsOversized { get; private set; }

    [ObservableProperty]
    public partial string MetadataTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string MetadataType { get; private set; } = "";

    [ObservableProperty]
    public partial string MetadataSize { get; private set; } = "";

    [ObservableProperty]
    public partial string MetadataDigest { get; private set; } = "";

    public bool ShowMetadata => IsBinary || IsOversized;

    public bool ShowText => !ShowMetadata;

    public bool IsReadOnly => true;

    public string? CustomFontFamily => _options.CurrentValue.CodeFontFamily;

    public double FontSize => _options.CurrentValue.CodeFontSize > 0 ? _options.CurrentValue.CodeFontSize : 13;

    /// <summary>Decodes <paramref name="bytes"/> unless the file is binary or oversize, then replaces the content.</summary>
    /// <param name="fileType">The server file type (<c>text</c>, <c>utf16</c>, <c>binary+...</c>), when known.</param>
    /// <param name="digest">The revision digest, when known.</param>
    public async Task SetContentAsync(
        string fileName, byte[] bytes, string? fileType = null, string? digest = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(bytes);
        ct.ThrowIfCancellationRequested();

        var binary = IsBinaryContent(fileType, bytes);
        var oversized = !binary && bytes.LongLength > MaxTextFileBytes;
        if (binary || oversized)
        {
            Text = "";
            LanguageId = GetLanguageId(fileName);
            IsBinary = binary;
            IsOversized = oversized;
            MetadataTitle = binary ? "Binary file" : "File too large to display";
            MetadataType = string.IsNullOrWhiteSpace(fileType) ? "unknown" : fileType;
            MetadataSize = FormatSize(bytes.LongLength);
            MetadataDigest = string.IsNullOrWhiteSpace(digest) ? "not available" : digest;
            return;
        }

        var decoded = await Task.Run(() => TextFileCodec.Decode(bytes).JoinedLf, ct);
        ct.ThrowIfCancellationRequested();
        Text = decoded;
        LanguageId = GetLanguageId(fileName);
        IsBinary = false;
        IsOversized = false;
        MetadataTitle = "";
        MetadataType = "";
        MetadataSize = "";
        MetadataDigest = "";
    }

    /// <summary>True when the server type says binary or the bytes contain a NUL in the probe range.</summary>
    public static bool IsBinaryContent(string? fileType, ReadOnlySpan<byte> bytes) =>
        (fileType is not null && BinaryTypePrefixes.Any(prefix => fileType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        || TextFileCodec.LooksBinary(bytes);

    /// <summary>Maps a file name's extension to a TextMate language id; unknown extensions are plain text.</summary>
    public static string GetLanguageId(string fileName)
    {
        var name = fileName.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        var dot = name.LastIndexOf('.');
        var extension = slash < dot ? name[dot..].ToLowerInvariant() : "";
        return extension switch
        {
            ".c" or ".cc" or ".cpp" or ".cxx" or ".h" or ".hh" or ".hpp" or ".hxx" or ".inl" or ".ipp"
                or ".m" or ".mm" or ".cu" or ".cuh" => "cpp",
            ".cs" or ".csx" => "csharp",
            ".py" or ".pyw" => "python",
            ".js" or ".mjs" or ".cjs" => "javascript",
            ".jsx" => "javascriptreact",
            ".ts" => "typescript",
            ".tsx" => "typescriptreact",
            ".html" or ".htm" => "html",
            ".css" => "css",
            ".scss" => "scss",
            ".less" => "less",
            ".json" or ".uplugin" or ".uproject" => "json",
            ".jsonc" => "jsonc",
            ".xml" or ".xsd" or ".xaml" or ".axaml" or ".svg" => "xml",
            ".ini" or ".cfg" or ".conf" => "ini",
            ".yml" or ".yaml" => "yaml",
            ".md" or ".markdown" => "markdown",
            ".sh" or ".bash" or ".zsh" => "shellscript",
            ".bat" or ".cmd" => "bat",
            ".ps1" or ".psm1" => "powershell",
            ".lua" => "lua",
            ".java" => "java",
            ".kt" or ".kts" => "kotlin",
            ".go" => "go",
            ".rs" => "rust",
            ".rb" => "ruby",
            ".php" => "php",
            ".sql" => "sql",
            ".toml" => "toml",
            ".cmake" => "cmake",
            ".dockerfile" => "dockerfile",
            ".diff" or ".patch" => "diff",
            _ => "plaintext",
        };
    }

    /// <summary>Human-readable byte count for the metadata card.</summary>
    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var number = unit == 0
            ? bytes.ToString("N0", CultureInfo.CurrentCulture)
            : value.ToString("0.#", CultureInfo.CurrentCulture);
        return $"{number} {units[unit]} ({bytes.ToString("N0", CultureInfo.CurrentCulture)} bytes)";
    }
}
