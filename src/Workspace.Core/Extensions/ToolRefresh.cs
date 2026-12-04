namespace Workspace.Core.Extensions;

/// <summary>What a tool may have changed (manifest <c>refreshOnExit</c>); published as a ChangeScope when it exits.</summary>
public enum ToolRefresh
{
    Pending,
    Submitted,

    /// <summary>The selected files.</summary>
    Files,
    Have,
}
