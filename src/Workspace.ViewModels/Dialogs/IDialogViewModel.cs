namespace Workspace.ViewModels.Dialogs;

/// <summary>What the dialog host needs from a dialog ViewModel. Derive from <see cref="DialogViewModel{TResult}"/>.</summary>
public interface IDialogViewModel
{
    string Title { get; }

    /// <summary>The ViewModel finished (e.g. OK or Cancel clicked); the host closes the window.</summary>
    event EventHandler? CloseRequested;

    /// <summary>The user closed the window (title bar, Esc) without choosing.</summary>
    void Dismiss();
}
