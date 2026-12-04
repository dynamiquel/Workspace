using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Edits a changelist description; Ctrl+Enter saves.</summary>
public sealed partial class EditDescriptionDialogViewModel : DialogViewModel<string>
{
    public EditDescriptionDialogViewModel(int change, string description)
    {
        Change = change;
        Description = description;
    }

    public override string Title => Change == 0 ? "Edit default changelist description" : $"Edit change {Change}";

    public int Change { get; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [RelayCommand]
    private void Save() => Close(Description);

    [RelayCommand]
    private void Cancel() => Close(null);
}
