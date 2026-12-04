using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Password prompt for <c>p4 login</c>. Result is the password, or null when cancelled.</summary>
public sealed partial class LoginDialogViewModel(string user, string port, string? error) : DialogViewModel<string>
{
    public override string Title => "Log in to Perforce";

    public string Message { get; } = $"Enter the password for {user} on {port}.";

    /// <summary>Why the previous attempt failed, e.g. "Password invalid."</summary>
    public string? Error { get; } = error;

    public bool HasError => Error is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LogInCommand))]
    public partial string Password { get; set; } = "";

    [RelayCommand(CanExecute = nameof(CanLogIn))]
    private void LogIn() => Close(Password);

    [RelayCommand]
    private void Cancel() => Close(null);

    private bool CanLogIn() => Password.Length > 0;
}
