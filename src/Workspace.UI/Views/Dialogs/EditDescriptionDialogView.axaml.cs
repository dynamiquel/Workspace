using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Workspace.ViewModels.Dialogs;

namespace Workspace.UI.Views.Dialogs;

public partial class EditDescriptionDialogView : UserControl
{
    public EditDescriptionDialogView()
    {
        InitializeComponent();
        DescriptionBox.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        DescriptionBox.Focus();
        DescriptionBox.CaretIndex = DescriptionBox.Text?.Length ?? 0;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && DataContext is EditDescriptionDialogViewModel viewModel)
        {
            viewModel.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }
}
