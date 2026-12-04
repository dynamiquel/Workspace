namespace Workspace.ViewModels.Dialogs;

/// <summary>One line in the keyboard shortcuts dialog.</summary>
public sealed record ShortcutRow(string Keys, string Action, string Context);
