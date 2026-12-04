using Avalonia.Input;

namespace Workspace.UI.Views.Controls;

/// <summary>Drag payload used to move opened files onto a pending changelist card.</summary>
public static class ChangelistDragDrop
{
    public static readonly DataFormat<string> Format =
        DataFormat.CreateStringApplicationFormat("workspace-depot-paths");

    public static DataTransfer Create(IReadOnlyList<string> depotPaths)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(Format, string.Join('\n', depotPaths));
        transfer.Add(item);
        return transfer;
    }

    public static IReadOnlyList<string> Read(IDataTransfer transfer)
    {
        foreach (var item in transfer.Items)
        {
            if (item.TryGetValue(Format) is { Length: > 0 } text)
            {
                return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            }
        }

        return [];
    }
}
