namespace Workspace.Core.Backend;

/// <summary>Helpers for depot and client syntax paths (forward slashes).</summary>
public static class P4Path
{
    /// <summary>Escapes the p4 wildcard characters in a local or literal path: @ # % * -> %40 %23 %25 %2A.</summary>
    public static string EscapeForArg(string path) => path
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("@", "%40", StringComparison.Ordinal)
        .Replace("#", "%23", StringComparison.Ordinal)
        .Replace("*", "%2A", StringComparison.Ordinal);

    /// <summary>Reverses <see cref="EscapeForArg"/>, for display.</summary>
    public static string Unescape(string path) => path
        .Replace("%40", "@", StringComparison.Ordinal)
        .Replace("%23", "#", StringComparison.Ordinal)
        .Replace("%2A", "*", StringComparison.OrdinalIgnoreCase)
        .Replace("%25", "%", StringComparison.Ordinal);

    public static string FileName(string depotOrClientPath)
    {
        var slash = depotOrClientPath.LastIndexOf('/');
        return slash < 0 ? depotOrClientPath : depotOrClientPath[(slash + 1)..];
    }

    /// <summary>The containing folder, e.g. <c>//demo/Dev/a.cpp</c> -> <c>//demo/Dev</c>. Empty for a depot root.</summary>
    public static string Parent(string depotOrClientPath)
    {
        var path = depotOrClientPath.TrimEnd('/');
        var slash = path.LastIndexOf('/');
        return slash <= 1 ? "" : path[..slash];
    }

    public static string Combine(string dir, string child) => dir.TrimEnd('/') + "/" + child.TrimStart('/');
}
