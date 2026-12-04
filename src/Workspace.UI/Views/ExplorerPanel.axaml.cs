using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Workspace.ViewModels.Explorer;

namespace Workspace.UI.Views;

public partial class ExplorerPanel : UserControl
{
    public ExplorerPanel()
    {
        InitializeComponent();
        PathBox.AddHandler(KeyDownEvent, OnPathKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ExplorerViewModel model)
        {
            _ = model.GoToPathCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }
}
