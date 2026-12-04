using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Confirmation or error message. Result is true when confirmed.</summary>
public sealed partial class MessageDialogViewModel(string title, string message, string confirmText = "OK", string? cancelText = "Cancel",
                                                   bool destructive = false, bool isError = false) : DialogViewModel<bool>
{
    public override string Title { get; } = title;

    public string Message { get; } = message;

    public string ConfirmText { get; } = confirmText;

    public string? CancelText { get; } = cancelText;

    public bool HasCancel => CancelText is not null;

    public bool IsDestructive { get; } = destructive;

    public bool IsError { get; } = isError;

    [RelayCommand]
    private void Confirm() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);
}
