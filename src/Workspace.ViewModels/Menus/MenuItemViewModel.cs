using System.Windows.Input;

namespace Workspace.ViewModels.Menus;

/// <summary>An immutable menu entry for a bound menu (Tools menu, connection menu, context menus). Rebuild the list to change it.</summary>
public sealed class MenuItemViewModel(
    string header, ICommand? command = null, string? toolTip = null, bool isEnabled = true, bool isChecked = false,
    IReadOnlyList<MenuItemViewModel>? children = null)
{
    public const string SeparatorHeader = "-";

    /// <summary>"-" renders as a separator.</summary>
    public string Header { get; } = header;

    public ICommand? Command { get; } = command;

    /// <summary>Also shown while disabled, e.g. why a tool cannot run.</summary>
    public string? ToolTip { get; } = toolTip;

    public bool IsEnabled { get; } = isEnabled;

    public bool IsChecked { get; } = isChecked;

    /// <summary>Nested entries; non-empty items become a submenu.</summary>
    public IReadOnlyList<MenuItemViewModel> Children { get; } = children ?? [];

    public bool HasChildren => Children.Count > 0;

    public bool IsSeparator => Header == SeparatorHeader;

    public static MenuItemViewModel Separator() => new(SeparatorHeader, isEnabled: false);

    /// <summary>A disabled group caption.</summary>
    public static MenuItemViewModel Caption(string text) => new(text, isEnabled: false);
}
