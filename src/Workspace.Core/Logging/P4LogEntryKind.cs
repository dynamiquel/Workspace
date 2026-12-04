namespace Workspace.Core.Logging;

public enum P4LogEntryKind
{
    /// <summary>A p4 command; updated in place when it finishes.</summary>
    Command,

    /// <summary>A line an extension tool wrote to stdout.</summary>
    ToolOutput,

    /// <summary>A line an extension tool wrote to stderr.</summary>
    ToolError,

    /// <summary>A tool started or exited.</summary>
    ToolStatus,
}
