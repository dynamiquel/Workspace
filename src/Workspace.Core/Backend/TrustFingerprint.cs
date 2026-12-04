using System.Text.RegularExpressions;

namespace Workspace.Core.Backend;

/// <summary>Finds an SSL key fingerprint (<c>AB:CD:...</c>) in p4 trust messages.</summary>
public static partial class TrustFingerprint
{
    public static string? Find(string? text) =>
        text is not null && FingerprintRegex().Match(text) is { Success: true } match ? match.Value : null;

    // SHA-1 is 20 bytes; newer servers may send longer keys.
    [GeneratedRegex(@"\b[0-9A-Fa-f]{2}(?::[0-9A-Fa-f]{2}){19,}\b")]
    private static partial Regex FingerprintRegex();
}
