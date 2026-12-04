using System.Text.Json.Serialization;

namespace Workspace.Core.Extensions;

/// <summary><c>&lt;extensions&gt;/&lt;folder&gt;/extension.json</c>.</summary>
public sealed record ExtensionManifest
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public ExtensionWhen? When { get; init; }

    public IReadOnlyList<ExtensionTool> Tools { get; init; } = [];

    /// <summary>Built-in action name to tool id, e.g. <c>"changelist.submit": "ex.submit"</c>.</summary>
    public IReadOnlyDictionary<string, string> Overrides { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<BadgeRule> Badges { get; init; } = [];

    /// <summary>The folder holding <c>extension.json</c>; null for the imported P4V tools.</summary>
    [JsonIgnore]
    public string? Directory { get; init; }

    public bool AppliesTo(string port, string user) => When?.Matches(port, user) ?? true;
}
