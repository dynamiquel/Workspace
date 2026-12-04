namespace Workspace.ViewModels.Dialogs;

/// <summary>Base for dialogs shown with <c>IDialogService.ShowAsync&lt;TResult&gt;</c>. Dismissing leaves the default result.</summary>
public abstract class DialogViewModel<TResult> : ViewModelBase, IDialogViewModel
{
    public abstract string Title { get; }

    public TResult? Result { get; private set; }

    public bool IsClosed { get; private set; }

    public event EventHandler? CloseRequested;

    public void Dismiss()
    {
        if (!IsClosed)
        {
            IsClosed = true;
            OnDismissed();
        }
    }

    protected void Close(TResult? result)
    {
        if (IsClosed)
        {
            return;
        }

        Result = result;
        IsClosed = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    protected virtual void OnDismissed()
    {
    }
}
