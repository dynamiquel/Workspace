using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Workspace.UI.Views.Dialogs;

public partial class ConnectionDialogView : UserControl
{
    public ConnectionDialogView()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        PortBox.Focus();
    }
}
