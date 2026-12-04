using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Models;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Previews the files reconcile would open, with checkboxes; the result is the selected entries.</summary>
public sealed partial class ReconcilePreviewDialogViewModel : DialogViewModel<IReadOnlyList<ReconcileEntry>>
{
    private bool _syncingSelection;

    public ReconcilePreviewDialogViewModel(string folderName, IReadOnlyList<ReconcileEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        FolderName = folderName;
        Rows = [.. entries.Select(entry => new ReconcileRowViewModel(entry))];
        foreach (var row in Rows)
        {
            row.PropertyChanged += (_, e) => OnRowSelectionChanged(row, e.PropertyName);
        }
    }

    public override string Title => "Reconcile offline work";

    public string FolderName { get; }

    public ObservableCollection<ReconcileRowViewModel> Rows { get; }

    public int SelectedCount => Rows.Count(row => row.IsSelected);

    [ObservableProperty]
    public partial bool AllSelected { get; set; } = true;

    partial void OnAllSelectedChanged(bool value)
    {
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;
        foreach (var row in Rows)
        {
            row.IsSelected = value;
        }

        _syncingSelection = false;
        OnPropertyChanged(nameof(SelectedCount));
    }

    private void OnRowSelectionChanged(ReconcileRowViewModel row, string? propertyName)
    {
        if (propertyName != nameof(ReconcileRowViewModel.IsSelected))
        {
            return;
        }

        OnPropertyChanged(nameof(SelectedCount));
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;
        AllSelected = Rows.All(candidate => candidate.IsSelected);
        _syncingSelection = false;
    }

    [RelayCommand]
    private void Reconcile() => Close([.. Rows.Where(row => row.IsSelected).Select(row => row.Entry)]);

    [RelayCommand]
    private void Cancel() => Close(null);
}

/// <summary>One previewed local change.</summary>
public sealed partial class ReconcileRowViewModel(ReconcileEntry entry) : ObservableObject
{
    public ReconcileEntry Entry { get; } = entry;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    public string Name => Core.Backend.P4Path.Unescape(Core.Backend.P4Path.FileName(Entry.DepotPath));

    public string Action => Entry.Action;

    public string Path => Entry.DepotPath;

    public string Detail => Entry.WorkRev is { } rev ? $"working rev {rev}" : Entry.Type ?? "";
}
