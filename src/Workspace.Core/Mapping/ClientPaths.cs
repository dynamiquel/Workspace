using Workspace.Core.Backend;

namespace Workspace.Core.Mapping;

/// <summary>
/// Translation between <c>//client/...</c> (escaped) and local paths under the client root. Both directions
/// return null for paths outside the root, including any with <c>.</c> or <c>..</c> segments, so a translated
/// path is always safe to write to.
/// </summary>
internal static class ClientPaths
{
    public static string? ClientToLocal(string clientPath, string clientName, string root, bool caseSensitive)
    {
        var prefix = $"//{clientName}";
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!clientPath.StartsWith(prefix, comparison)
            || (clientPath.Length > prefix.Length && clientPath[prefix.Length] != '/'))
        {
            return null;
        }

        var trimmedRoot = TrimRoot(root);
        var relative = clientPath[prefix.Length..].Trim('/');
        if (relative.Length == 0)
        {
            return root;
        }

        var segments = relative.Split('/').Select(P4Path.Unescape).ToList();
        if (segments.Any(IsRelativeSegment))
        {
            return null;
        }

        return trimmedRoot + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, segments);
    }

    /// <summary>Null when <paramref name="localPath"/> is not under <paramref name="root"/>. Root compare ignores case on Windows.</summary>
    public static string? LocalToClient(string localPath, string clientName, string root)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var trimmedRoot = TrimRoot(root);
        if (!localPath.StartsWith(trimmedRoot, comparison))
        {
            return null;
        }

        if (localPath.Length == trimmedRoot.Length)
        {
            return $"//{clientName}";
        }

        if (localPath[trimmedRoot.Length] != '/' && !(OperatingSystem.IsWindows() && localPath[trimmedRoot.Length] == '\\'))
        {
            return null;
        }

        // Backslash is an ordinary file name character outside Windows.
        char[] separators = OperatingSystem.IsWindows() ? ['/', '\\'] : ['/'];
        var segments = localPath[(trimmedRoot.Length + 1)..].Split(separators, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(IsRelativeSegment))
        {
            return null;
        }

        return $"//{clientName}/{string.Join('/', segments.Select(P4Path.EscapeForArg))}";
    }

    private static bool IsRelativeSegment(string segment) => segment is "." or "..";

    private static string TrimRoot(string root) => root.TrimEnd('/', '\\');
}
