using System.Windows.Input;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// One item in the action bar above a merge change (VS Code code lens style). A null <see cref="Command"/> is a status
/// label; a non-null <see cref="IsChecked"/> draws a check box.
/// </summary>
public sealed record MergeHeaderAction(string Label, ICommand? Command, bool? IsChecked = null, LineTone Tone = LineTone.None);
