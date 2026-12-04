using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Asks for the destination of a rename/move; the result is the new client or local path.</summary>
public sealed partial class MoveFileDialogViewModel : DialogViewModel<string>
{
    public MoveFileDialogViewModel(string fileName, string currentPath)
    {
        FileName = fileName;
        OriginalPath = currentPath;
        NewPath = currentPath;
    }

    public override string Title => "Rename or move";

    public string FileName { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    public partial string NewPath { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    partial void OnNewPathChanged(string value) => Error = null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    public partial string? OriginalPath { get; set; }

    [RelayCommand(CanExecute = nameof(CanMove))]
    private void Move()
    {
        var path = NewPath.Trim();
        if (path.Length == 0)
        {
            Error = "Enter the new path.";
            return;
        }

        if (string.Equals(path, OriginalPath?.Trim(), StringComparison.Ordinal))
        {
            Error = "The new path is the same as the old one.";
            return;
        }

        Close(path);
    }

    [RelayCommand]
    private void Cancel() => Close(null);

    private bool CanMove() => NewPath is { Length: > 0 } && OriginalPath is not null;
}
