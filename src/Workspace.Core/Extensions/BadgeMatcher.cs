using System.Text.RegularExpressions;

namespace Workspace.Core.Extensions;

/// <summary>Matches extension badge rules against a changelist description.</summary>
public static class BadgeMatcher
{
    public const int MaxBadges = 6;

    public static IReadOnlyList<Badge> Compute(
        IEnumerable<ExtensionManifest> extensions, string port, string user, string description)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(description);

        var badges = new List<Badge>();
        foreach (var extension in extensions)
        {
            if (!extension.AppliesTo(port, user))
            {
                continue;
            }

            foreach (var rule in extension.Badges)
            {
                if (badges.Count >= MaxBadges || string.IsNullOrWhiteSpace(rule.Pattern) || string.IsNullOrWhiteSpace(rule.Name))
                {
                    continue;
                }

                Match match;
                try
                {
                    match = Regex.Match(description, rule.Pattern);
                }
                catch (ArgumentException)
                {
                    // An invalid pattern in a hand-written manifest must not break the pending panel.
                    continue;
                }

                if (!match.Success)
                {
                    continue;
                }

                try
                {
                    var text = match.Result(rule.Name);
                    var url = string.IsNullOrWhiteSpace(rule.Url) ? null : match.Result(rule.Url);
                    badges.Add(new Badge(text, string.IsNullOrWhiteSpace(rule.Color) ? "#95b1cc" : rule.Color, url));
                }
                catch (ArgumentException)
                {
                    // A substitution refers to a group the pattern does not have.
                }
            }
        }

        return badges;
    }
}
