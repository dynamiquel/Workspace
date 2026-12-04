namespace Workspace.TestServer;

/// <summary>What <see cref="SeedData.SeedStandardAsync"/> created. File properties are depot paths.</summary>
public sealed record SeedInfo
{
    public required string MainStream { get; init; }

    public required string DevStream { get; init; }

    public required string MainClient { get; init; }

    /// <summary>The default client of <see cref="P4TestServer"/>, on <see cref="DevStream"/>.</summary>
    public required string DevClient { get; init; }

    public required string DevClientRoot { get; init; }

    /// <summary>A second user whose client opens and locks files, for "opened/locked by other" states.</summary>
    public required string OtherUser { get; init; }

    public required string OtherClient { get; init; }

    public required string OtherClientRoot { get; init; }

    /// <summary>The submit that added every Dev file.</summary>
    public required int InitialChange { get; init; }

    /// <summary>Has three revisions; <see cref="HistoryChanges"/> lists their changes, oldest first.</summary>
    public required string HistoryFile { get; init; }

    public required IReadOnlyList<int> HistoryChanges { get; init; }

    /// <summary>Have #1, head #2.</summary>
    public required string OutdatedFile { get; init; }

    /// <summary>Opened for edit in the default changelist with a pending resolve against #2.</summary>
    public required string UnresolvedFile { get; init; }

    /// <summary>Numbered pending changelist with two edited files, both shelved as they are on disk.</summary>
    public required int PendingChange { get; init; }

    public required IReadOnlyList<string> PendingFiles { get; init; }

    /// <summary>Opened for edit by <see cref="OtherUser"/> (also in <see cref="PendingFiles"/>).</summary>
    public required string OtherOpenedFile { get; init; }

    /// <summary>Type <c>binary</c>; opened and locked by <see cref="OtherUser"/>.</summary>
    public required string LockedFile { get; init; }

    public required string BinaryFile { get; init; }

    /// <summary>Text file whose working copy has CRLF line endings.</summary>
    public required string CrlfFile { get; init; }

    /// <summary>UTF-8 with BOM; the server types it <c>utf8</c>.</summary>
    public required string Utf8BomFile { get; init; }

    /// <summary>Type <c>utf16</c>; working copy is UTF-16 LE with BOM.</summary>
    public required string Utf16File { get; init; }

    /// <summary>Local name <c>odd@name#1.txt</c>; this is the escaped depot path.</summary>
    public required string OddNameFile { get; init; }

    /// <summary>Lives in <see cref="MainStream"/> and is imported into the Dev client.</summary>
    public required string SharedFile { get; init; }

    /// <summary>Local path of a <see cref="DevStream"/> depot file in <see cref="DevClientRoot"/>.</summary>
    public string DevLocalPath(string depotPath)
    {
        var prefix = DevStream + "/";
        if (!depotPath.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"{depotPath} is not under {DevStream}", nameof(depotPath));
        }

        var relative = Uri.UnescapeDataString(depotPath[prefix.Length..]);
        return Path.Combine([DevClientRoot, .. relative.Split('/')]);
    }
}
