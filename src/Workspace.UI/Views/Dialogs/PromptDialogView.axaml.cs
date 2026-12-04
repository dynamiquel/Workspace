using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Workspace.UI.Views.Dialogs;

public partial class PromptDialogView : UserControl
{
    public PromptDialogView()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Input.Focus();
        Input.SelectAll();
    }
}
