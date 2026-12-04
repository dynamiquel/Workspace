namespace Workspace.ViewModels.Documents;

/// <summary>Background tint of one editor line in a diff or merge pane.</summary>
public enum LineTone
{
    None,
    Removed,
    Inserted,
    Incoming,
    Current,
    Conflict,
    Resolved,
}
