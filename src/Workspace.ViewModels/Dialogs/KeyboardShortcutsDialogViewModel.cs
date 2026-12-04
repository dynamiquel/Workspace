using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>The keyboard shortcuts dialog (F1, or the top bar menu).</summary>
public sealed partial class KeyboardShortcutsDialogViewModel : DialogViewModel<bool>
{
    public override string Title => "Keyboard shortcuts";

    public IReadOnlyList<ShortcutRow> Shortcuts { get; } =
    [
        new("F1", "Show this list", "Global"),
        new("Ctrl+,", "Open Settings", "Global"),
        new("F5", "Refresh the active panel or document", "Global"),
        new("Ctrl+Shift+E", "Show the Depot activity", "Global"),
        new("Ctrl+Shift+W", "Show the Workspace activity", "Global"),
        new("Ctrl+Shift+G", "Show Pending changelists", "Global"),
        new("Ctrl+Shift+H", "Show Submitted changelists", "Global"),
        new("Ctrl+G", "Find a changelist by number", "Global"),
        new("Ctrl+W", "Close the active tab", "Tabs"),
        new("Ctrl+`", "Show or hide the log panel", "Log"),
        new("Up / Down", "Move through the tree, list or table", "Lists"),
        new("Right", "Expand a folder or move to its first child", "Explorer"),
        new("Left", "Collapse a folder or move to its parent", "Explorer"),
        new("Enter", "Open the selection pinned; retry a failed load", "Explorer"),
        new("Shift+F10", "Open the context menu for the selection", "Lists"),
        new("Tab / Shift+Tab", "Move focus; Enter or Space runs the focused control", "Dialogs and panels"),
        new("Enter", "Run the default button", "Dialogs"),
        new("Esc", "Cancel and close", "Dialogs"),
        new("Ctrl+F", "Find text in a code or diff editor", "Editors"),
        new("Ctrl+C / Ctrl+V", "Copy and paste", "Editors"),
        new("Ctrl+X / Ctrl+A", "Cut and select all", "Editors"),
        new("Ctrl+Z / Ctrl+Y", "Undo and redo edits in a writable editor", "Editors"),
        new("Ctrl+S", "Save the working file (editable diff)", "Diff"),
        new("F7 / Shift+F7", "Next / previous change", "Diff"),
        new("Alt+F5", "Revert the current change in an editable diff", "Diff"),
    ];

    [RelayCommand]
    private void CloseDialog() => Close(true);
}
