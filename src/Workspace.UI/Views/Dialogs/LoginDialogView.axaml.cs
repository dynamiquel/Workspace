using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Workspace.UI.Views.Dialogs;

public partial class LoginDialogView : UserControl
{
    public LoginDialogView()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Password.Focus();
    }
}
