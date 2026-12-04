namespace Workspace.Core.Settings;

/// <summary>
/// Top bar picker options, section <c>Pickers</c>. Separate from <see cref="UiState"/>, which the shell rewrites
/// whole on every layout save. User settings only.
/// </summary>
public sealed class PickerState
{
    public const string SectionName = "Pickers";

    /// <summary>List workspaces whose Host is another machine; they refuse commands from here.</summary>
    public bool IncludeRemoteWorkspaces { get; set; }
}
