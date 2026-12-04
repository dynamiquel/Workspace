using System.Globalization;
using System.Text;
using Workspace.Core.Util;

namespace Workspace.Core.Extensions;

/// <summary>
/// Expands extension tool placeholders in a tool's exe, args and working folder. The template is split first
/// (double quotes group), then each token is expanded, so a value with spaces stays one argument.
/// A token that is only <c>{depotPaths}</c> or <c>{localPaths}</c> becomes one argument per path; inside a
/// longer token the paths are joined with spaces, each quoted if it contains one. <c>{{</c> and <c>}}</c> are literal braces.
/// </summary>
public static class ToolArgumentExpander
{
    public const string Changelist = "cl";
    public const string Port = "port";
    public const string User = "user";
    public const string Client = "client";
    public const string Stream = "stream";
    public const string Root = "root";
    public const string DepotPaths = "depotPaths";
    public const string LocalPaths = "localPaths";
    public const string DepotPath = "depotPath";
    public const string LocalPath = "localPath";

    /// <summary>Folder of the first local path (P4V's <c>%f</c> start folder).</summary>
    public const string LocalDir = "localDir";

    public static IReadOnlyList<string> Placeholders { get; } =
        [Changelist, Port, User, Client, Stream, Root, DepotPaths, LocalPaths, DepotPath, LocalPath, LocalDir];

    private static readonly HashSet<string> PathPlaceholders = [DepotPaths, LocalPaths, DepotPath, LocalPath, LocalDir];

    public static ToolExpansion Expand(ExtensionTool tool, ToolSelection selection)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(selection);
        if (tool.DisabledReason is not null)
        {
            return ToolExpansion.Disabled(tool.DisabledReason);
        }

        if (string.IsNullOrWhiteSpace(tool.Exe))
        {
            return ToolExpansion.Disabled("The tool has no executable.");
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var template in new[] { tool.Exe, tool.Args, tool.WorkingDirectory ?? "" })
        {
            if (Scan(template, used) is { } problem)
            {
                return ToolExpansion.Disabled(problem);
            }
        }

        foreach (var name in used)
        {
            if (Missing(name, selection) is { } reason)
            {
                return ToolExpansion.Disabled(reason);
            }
        }

        if (tool.SingleSelection && used.Overlaps(PathPlaceholders) && Math.Max(selection.DepotPaths.Count, selection.LocalPaths.Count) > 1)
        {
            return ToolExpansion.Disabled("This tool runs on one file at a time; select a single file.");
        }

        if (Contains(tool.Exe, DepotPaths) || Contains(tool.Exe, LocalPaths))
        {
            return ToolExpansion.Disabled("A path list cannot be part of the executable.");
        }

        var arguments = new List<string>();
        foreach (var token in PlatformShell.SplitCommandLine(tool.Args))
        {
            if (token == "{" + DepotPaths + "}")
            {
                arguments.AddRange(selection.DepotPaths);
            }
            else if (token == "{" + LocalPaths + "}")
            {
                arguments.AddRange(selection.LocalPaths);
            }
            else
            {
                arguments.Add(Substitute(token, selection));
            }
        }

        var exeTokens = PlatformShell.SplitCommandLine(tool.Exe);
        return new ToolExpansion
        {
            Executable = Substitute(exeTokens.Count == 1 ? exeTokens[0] : tool.Exe.Trim(), selection),
            Arguments = arguments,
            WorkingDirectory = string.IsNullOrWhiteSpace(tool.WorkingDirectory) ? null : Substitute(tool.WorkingDirectory.Trim(), selection),
        };
    }

    public static string QuoteIfNeeded(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length == 0 || value.Any(char.IsWhiteSpace) ? "\"" + value + "\"" : value;
    }

    // Collects placeholder names; returns a problem for an unknown name or a stray brace.
    private static string? Scan(string template, HashSet<string> used)
    {
        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c is '{' or '}' && i + 1 < template.Length && template[i + 1] == c)
            {
                i++;
                continue;
            }

            if (c == '}')
            {
                return "Unmatched '}' in the tool's arguments (write }} for a literal brace).";
            }

            if (c != '{')
            {
                continue;
            }

            var end = template.IndexOf('}', i + 1);
            if (end < 0)
            {
                return "Unclosed '{' in the tool's arguments (write {{ for a literal brace).";
            }

            var name = template[(i + 1)..end];
            if (!Placeholders.Contains(name, StringComparer.Ordinal))
            {
                return $"Unknown placeholder {{{name}}}. Known: {string.Join(", ", Placeholders.Select(p => "{" + p + "}"))}.";
            }

            used.Add(name);
            i = end;
        }

        return null;
    }

    private static string? Missing(string name, ToolSelection selection) => name switch
    {
        Changelist when selection.Changelist is null => "Needs a changelist; run it from a changelist's menu.",
        Client when selection.Client is null => "Needs a workspace.",
        Root when selection.Root is null => "Needs a workspace.",
        Stream when selection.Stream is null => "Needs a stream workspace.",
        DepotPaths or DepotPath when selection.DepotPaths.Count == 0 => "Needs selected files; run it from a file's menu.",
        LocalPaths or LocalPath or LocalDir when selection.LocalPaths.Count == 0 => "Needs selected files in the workspace.",
        _ => null,
    };

    private static bool Contains(string template, string name) => template.Contains("{" + name + "}", StringComparison.Ordinal);

    private static string Substitute(string token, ToolSelection selection)
    {
        var builder = new StringBuilder(token.Length);
        for (var i = 0; i < token.Length; i++)
        {
            var c = token[i];
            if (c is '{' or '}' && i + 1 < token.Length && token[i + 1] == c)
            {
                builder.Append(c);
                i++;
            }
            else if (c == '{')
            {
                var end = token.IndexOf('}', i + 1);
                builder.Append(Value(token[(i + 1)..end], selection));
                i = end;
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string Value(string name, ToolSelection selection) => name switch
    {
        Changelist => selection.Changelist is 0 ? "default" : selection.Changelist!.Value.ToString(CultureInfo.InvariantCulture),
        Port => selection.Port,
        User => selection.User,
        Client => selection.Client!,
        Stream => selection.Stream!,
        Root => selection.Root!,
        DepotPaths => string.Join(' ', selection.DepotPaths.Select(QuoteIfNeeded)),
        LocalPaths => string.Join(' ', selection.LocalPaths.Select(QuoteIfNeeded)),
        DepotPath => selection.DepotPaths[0],
        LocalPath => selection.LocalPaths[0],
        LocalDir => Path.GetDirectoryName(selection.LocalPaths[0]) ?? selection.LocalPaths[0],
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown placeholder."),
    };
}
