using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>P4's Ctrl+G Find Changelist box: a changelist number to open.</summary>
public sealed partial class FindChangelistDialogViewModel : DialogViewModel<int>
{
    public override string Title => "Find changelist";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand))]
    public partial string ChangeText { get; set; } = "";

    [ObservableProperty]
    public partial string? Error { get; set; }

    partial void OnChangeTextChanged(string value) => Error = null;

    [RelayCommand(CanExecute = nameof(HasText))]
    private void Find()
    {
        if (!int.TryParse(ChangeText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var change)
            || change <= 0)
        {
            Error = "Enter a positive changelist number.";
            return;
        }

        Close(change);
    }

    [RelayCommand]
    private void Cancel() => Close(0);

    private bool HasText() => !string.IsNullOrWhiteSpace(ChangeText);
}
