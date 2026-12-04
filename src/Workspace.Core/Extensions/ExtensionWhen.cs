namespace Workspace.Core.Extensions;

/// <summary>Which connections an extension applies to. Patterns use <c>*</c> wildcards, case-insensitive; a missing one matches all.</summary>
public sealed record ExtensionWhen
{
    public string? Port { get; init; }

    public string? User { get; init; }

    public bool Matches(string port, string user) => IsMatch(Port, port) && IsMatch(User, user);

    public static bool IsMatch(string? pattern, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        // Greedy matching with backtracking to the last '*': linear for typical patterns, no regex needed.
        int p = 0, v = 0, star = -1, starValue = 0;
        while (v < value.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                starValue = v;
            }
            else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(value[v]))
            {
                p++;
                v++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                v = ++starValue;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
