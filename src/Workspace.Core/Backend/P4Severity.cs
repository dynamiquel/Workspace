namespace Workspace.Core.Backend;

/// <summary>p4 message severity; values match the <c>severity</c> field of <c>-Mj</c> messages.</summary>
public enum P4Severity
{
    Empty = 0,
    Info = 1,
    Warning = 2,
    Failed = 3,
    Fatal = 4,
}
