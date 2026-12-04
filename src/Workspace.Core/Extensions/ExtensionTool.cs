using System.Text.Json.Serialization;

namespace Workspace.Core.Extensions;

/// <summary>An external executable with an argument template. Placeholders are expanded by <see cref="ToolArgumentExpander"/>.</summary>
public sealed record ExtensionTool
{
    public string Id { get; init; } = "";

    public string Label { get; init; } = "";

    /// <summary>Optional submenu path under the extension, e.g. ["UE Toolbox"] for UE Toolbox &gt; Convert to Edit.</summary>
    public IReadOnlyList<string> MenuPath { get; init; } = [];

    /// <summary>A path relative to the extension folder, an absolute path, or a name looked up on PATH.</summary>
    public string Exe { get; init; } = "";

    public string Args { get; init; } = "";

    /// <summary>Start folder; placeholders allowed. Default: the extension folder.</summary>
    public string? WorkingDirectory { get; init; }

    public IReadOnlyList<ToolMenuContext> Contexts { get; init; } = [ToolMenuContext.Global];

    public IReadOnlyList<ToolRefresh> RefreshOnExit { get; init; } = [];

    /// <summary>Shows the log panel when the tool starts. Output always goes to the log.</summary>
    public bool ShowOutput { get; init; }

    /// <summary>Disabled when more than one file is selected (P4V's lowercase <c>%f</c>/<c>%d</c>).</summary>
    public bool SingleSelection { get; init; }

    /// <summary>Set by the P4V importer for tools Workspace cannot run; never read from JSON.</summary>
    [JsonIgnore]
    public string? DisabledReason { get; init; }
}
