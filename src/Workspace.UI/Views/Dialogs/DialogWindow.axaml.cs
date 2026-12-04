using Avalonia.Controls;
using Avalonia.Input;
using Workspace.ViewModels.Dialogs;

namespace Workspace.UI.Views.Dialogs;

/// <summary>Hosts one dialog ViewModel; its view comes from the ViewLocator.</summary>
public partial class DialogWindow : Window
{
    private readonly IDialogViewModel? _dialog;

    public DialogWindow()
    {
        InitializeComponent();
    }

    public DialogWindow(IDialogViewModel dialog)
        : this()
    {
        _dialog = dialog;
        Title = dialog.Title;
        Host.Content = dialog;
        dialog.CloseRequested += OnCloseRequested;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_dialog is not null)
        {
            _dialog.CloseRequested -= OnCloseRequested;
            _dialog.Dismiss();
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();
}
