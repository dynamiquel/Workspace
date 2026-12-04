using System.Text;
using System.Text.RegularExpressions;
using Workspace.Core.Backend;

namespace Workspace.Core.Mapping;

/// <summary>Evaluates a client view (<c>client -o</c> <c>View0..N</c>) on the client side, without a server call.</summary>
public sealed class ClientViewMapper
{
    private readonly string _clientName;
    private readonly bool _caseSensitive;
    private readonly StringComparison _comparison;
    private readonly CompiledLine[] _compiled;

    public ClientViewMapper(string clientName, IEnumerable<string> viewLines, bool caseSensitive)
    {
        _clientName = clientName;
        _caseSensitive = caseSensitive;
        _comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var parsed = viewLines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(Parse).ToList();
        Lines = [.. parsed.Select(p => p.Line)];
        _compiled = [.. parsed.Select(p => new CompiledLine(
            p.Line,
            p.IsDitto,
            new Pattern(p.Line.DepotPattern, caseSensitive),
            new Pattern(p.Line.ClientPattern, caseSensitive)))];
    }

    public IReadOnlyList<ViewLine> Lines { get; }

    /// <summary>
    /// The last line whose client side matches decides, as in p4, but only if the depot file it maps from is
    /// not remapped elsewhere by a later line (a depot file has one client location). Overlay lines do not hide
    /// earlier lines.
    /// </summary>
    public bool IsClientFileMapped(string clientPath)
    {
        for (var i = _compiled.Length - 1; i >= 0; i--)
        {
            var line = _compiled[i];
            var match = line.Client.Match(clientPath);
            if (!match.Success)
            {
                continue;
            }

            if (line.Line.Type == MappingType.Exclude)
            {
                return false;
            }

            if (line.IsDitto || DepotMapsTo(line.Client.Translate(match, line.Depot), clientPath))
            {
                return true;
            }

            if (line.Line.Type == MappingType.Include)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>True when the folder could contain mapped files. Errs towards true; only whole-folder excludes hide it.</summary>
    public bool IsClientDirRelevant(string clientDirPath)
    {
        var dir = clientDirPath.TrimEnd('/');
        var dirSlash = dir + "/";
        for (var i = 0; i < _compiled.Length; i++)
        {
            var line = _compiled[i];
            var prefix = line.Client.LiteralPrefix;
            if (line.Line.Type == MappingType.Exclude
                || !(dirSlash.StartsWith(prefix, _comparison) || prefix.StartsWith(dirSlash, _comparison)))
            {
                continue;
            }

            if (!IsExcludedLater(i, dir))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The client location of a depot file, or null when no line maps it.</summary>
    public string? DepotToClient(string depotPath) => MapDepot(depotPath, isFolder: false);

    /// <summary>The client location of a depot folder, or null when no line maps it.</summary>
    public string? DepotToClientDir(string depotPath) => MapDepot(depotPath, isFolder: true);

    /// <summary>The depot path of a client file, or null when no line maps it.</summary>
    public string? ClientToDepot(string clientPath) => MapClient(clientPath, isFolder: false);

    /// <summary>The depot path of a client folder, or null when no line maps it.</summary>
    public string? ClientToDepotDir(string clientPath) => MapClient(clientPath, isFolder: true);

    public string? ClientToLocal(string clientPath, string root) => ClientPaths.ClientToLocal(clientPath, _clientName, root, _caseSensitive);

    public string? LocalToClient(string localPath, string root) => ClientPaths.LocalToClient(localPath, _clientName, root);

    private string? MapDepot(string depotPath, bool isFolder)
    {
        // A folder pattern ends in "/...", so the folder itself needs the separator the wildcard follows.
        var probe = isFolder && !depotPath.EndsWith('/') ? depotPath + "/" : depotPath;
        for (var i = _compiled.Length - 1; i >= 0; i--)
        {
            var line = _compiled[i];
            if (line.IsDitto)
            {
                continue;
            }

            var match = line.Depot.Match(probe);
            if (!match.Success)
            {
                continue;
            }

            if (line.Line.Type == MappingType.Exclude)
            {
                return null;
            }

            var clientPath = line.Depot.Translate(match, line.Client).TrimEnd('/');
            if (isFolder ? IsClientDirRelevant(clientPath) : IsClientFileMapped(clientPath))
            {
                return clientPath;
            }
        }

        return null;
    }

    private string? MapClient(string clientPath, bool isFolder)
    {
        var probe = isFolder && !clientPath.EndsWith('/') ? clientPath + "/" : clientPath;
        for (var i = _compiled.Length - 1; i >= 0; i--)
        {
            var line = _compiled[i];
            var match = line.Client.Match(probe);
            if (!match.Success)
            {
                continue;
            }

            if (line.Line.Type == MappingType.Exclude)
            {
                return null;
            }

            var depotPath = line.Client.Translate(match, line.Depot).TrimEnd('/');
            var probeDepot = isFolder ? depotPath + "/" : depotPath;
            var probeClient = isFolder ? clientPath + "/" : clientPath;
            if (line.IsDitto || DepotMapsTo(probeDepot, probeClient))
            {
                return depotPath;
            }
        }

        return null;
    }

    /// <summary>The last non-ditto line whose depot side matches decides where a depot file lands.</summary>
    private bool DepotMapsTo(string depotPath, string clientPath)
    {
        for (var j = _compiled.Length - 1; j >= 0; j--)
        {
            var line = _compiled[j];
            if (line.IsDitto)
            {
                continue;
            }

            var match = line.Depot.Match(depotPath);
            if (match.Success)
            {
                return line.Line.Type != MappingType.Exclude
                       && string.Equals(line.Depot.Translate(match, line.Client), clientPath, _comparison);
            }
        }

        return false;
    }

    private bool IsExcludedLater(int index, string dir)
    {
        for (var j = index + 1; j < _compiled.Length; j++)
        {
            var line = _compiled[j];
            if (line.Line.Type != MappingType.Exclude || !line.Line.ClientPattern.EndsWith("/...", StringComparison.Ordinal))
            {
                continue;
            }

            var folder = line.Line.ClientPattern[..^"/...".Length];
            if (line.Client.LiteralPrefix == folder + "/"
                && (dir.Equals(folder, _comparison) || dir.StartsWith(folder + "/", _comparison)))
            {
                return true;
            }
        }

        return false;
    }

    private static (ViewLine Line, bool IsDitto) Parse(string text)
    {
        var tokens = Tokenize(text.Trim());
        if (tokens.Count != 2)
        {
            throw new P4Exception(P4ErrorKind.ParseError, $"View line needs a depot and a client path: {text}");
        }

        var depot = tokens[0];
        var modifier = depot.Length > 0 ? depot[0] : ' ';
        var type = modifier switch
        {
            '-' => MappingType.Exclude,
            '+' or '&' => MappingType.Overlay,
            _ => MappingType.Include,
        };
        return (new ViewLine(type, type == MappingType.Include ? depot : depot[1..], tokens[1]), modifier == '&');
    }

    /// <summary>Whitespace-separated tokens; double quotes group a token and are removed (<c>"-//a b/..."</c> or <c>-"//a b/..."</c>).</summary>
    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var hasToken = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private sealed record CompiledLine(ViewLine Line, bool IsDitto, Pattern Depot, Pattern Client);

    /// <summary>One side of a view line: <c>...</c> -> <c>.*</c>, <c>*</c> and <c>%%n</c> -> <c>[^/]*</c>, anchored.</summary>
    private sealed class Pattern
    {
        private readonly Regex _regex;

        // Literal text and wildcards in order; a wildcard is "..." / "*" (paired by position) or "%%n" (paired by n).
        private readonly List<(string Text, bool IsWildcard)> _parts = [];

        public Pattern(string pattern, bool caseSensitive)
        {
            var regex = new StringBuilder("^");
            var literal = new StringBuilder();
            var positional = 0;
            LiteralPrefix = pattern;
            for (var i = 0; i < pattern.Length;)
            {
                var wildcard = string.CompareOrdinal(pattern, i, "...", 0, 3) == 0 ? "..."
                    : pattern[i] == '*' ? "*"
                    : IsNumbered(pattern, i) ? pattern.Substring(i, 3)
                    : null;
                if (wildcard is null)
                {
                    literal.Append(pattern[i]);
                    regex.Append(Regex.Escape(pattern[i].ToString()));
                    i++;
                    continue;
                }

                if (!_parts.Any(part => part.IsWildcard))
                {
                    LiteralPrefix = string.Concat(_parts.Select(part => part.Text)) + literal;
                }

                FlushLiteral(literal);
                var group = wildcard[0] == '%' ? "n" + wildcard[2] : "p" + positional++;
                regex.Append("(?<").Append(group).Append('>').Append(wildcard == "..." ? ".*" : "[^/]*").Append(')');
                _parts.Add((group, true));
                i += wildcard.Length;
            }

            FlushLiteral(literal);
            regex.Append('$');
            // NonBacktracking keeps matching linear for patterns with several '...'.
            var options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking | RegexOptions.ExplicitCapture;
            _regex = new Regex(regex.ToString(), caseSensitive ? options : options | RegexOptions.IgnoreCase);
        }

        /// <summary>Text before the first wildcard.</summary>
        public string LiteralPrefix { get; }

        public Match Match(string path) => _regex.Match(path);

        /// <summary>Fills <paramref name="target"/>'s wildcards with what this pattern's wildcards matched.</summary>
        public string Translate(Match match, Pattern target)
        {
            var builder = new StringBuilder();
            foreach (var (text, isWildcard) in target._parts)
            {
                builder.Append(isWildcard ? match.Groups[text].Value : text);
            }

            return builder.ToString();
        }

        private void FlushLiteral(StringBuilder literal)
        {
            if (literal.Length > 0)
            {
                _parts.Add((literal.ToString(), false));
                literal.Clear();
            }
        }

        private static bool IsNumbered(string pattern, int i) =>
            i + 2 < pattern.Length && pattern[i] == '%' && pattern[i + 1] == '%' && pattern[i + 2] is >= '1' and <= '9';
    }
}
