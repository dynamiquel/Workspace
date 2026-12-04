using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Workspace.ViewModels.Menus;

namespace Workspace.UI.Tests;

public sealed class MenuTreeViewTests
{
    [AvaloniaFact]
    public void BoundMenu_RendersNestedItemsAsSubmenus()
    {
        var group = new MenuItemViewModel("Group",
            children: [new MenuItemViewModel("Child"), new MenuItemViewModel("Other child")]);
        var menu = new Menu { ItemsSource = new[] { group } };
        menu.Classes.Add("bound");
        var window = new Window { Content = menu, Width = 360, Height = 240 };

        window.Show();
        window.UpdateLayout();

        Assert.NotNull(window.CaptureRenderedFrame());
        var item = Assert.Single(window.GetVisualDescendants().OfType<MenuItem>(), menuItem => Equals(menuItem.Header, "Group"));
        Assert.True(item.HasSubMenu);
        Assert.Equal(2, item.ItemCount);

        item.Open();
        window.UpdateLayout();
        var child = Assert.IsType<MenuItem>(item.ContainerFromIndex(0));
        Assert.False(child.HasSubMenu);
        window.Close();
    }
}
