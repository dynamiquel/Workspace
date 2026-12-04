using System.Globalization;
using Avalonia.Data.Converters;
using Workspace.UI.Themes;
using Workspace.ViewModels.Trees;

namespace Workspace.UI.Converters;

/// <summary>Maps a tree row's <see cref="ExplorerFileStatus"/> to its Codicon glyph; color comes from classes.</summary>
public sealed class FileStatusIconConverter : IValueConverter
{
    public static FileStatusIconConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ExplorerFileStatus status
            ? status switch
            {
                ExplorerFileStatus.Folder => Codicons.Folder,
                ExplorerFileStatus.LocalOnly => Codicons.GoToFile,
                ExplorerFileStatus.OpenedEdit => Codicons.Edit,
                ExplorerFileStatus.OpenedAdd => Codicons.Add,
                ExplorerFileStatus.OpenedDelete => Codicons.Trash,
                ExplorerFileStatus.OpenedMove => Codicons.ArrowUp,
                ExplorerFileStatus.Outdated => Codicons.CloudDownload,
                ExplorerFileStatus.NotSynced => Codicons.CloudDownload,
                ExplorerFileStatus.LockedByOther => Codicons.Lock,
                ExplorerFileStatus.OpenedByOther => Codicons.Account,
                ExplorerFileStatus.NeedsResolve => Codicons.Warning,
                _ => Codicons.CircleFilled,
            }
            : Codicons.CircleFilled;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
