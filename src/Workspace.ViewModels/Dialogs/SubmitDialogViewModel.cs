using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Submit dialog: editable description plus the files that will be submitted.</summary>
public sealed partial class SubmitDialogViewModel : DialogViewModel<SubmitRequest>
{
    public SubmitDialogViewModel(string number, string description, IReadOnlyList<SubmitFileRow> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Number = number;
        Description = description;
        Files = [.. files];
    }

    public override string Title => Number == "default" ? "Submit default changelist" : $"Submit change {Number}";

    public string Number { get; }

    [ObservableProperty]
    public partial string Description { get; set; }

    public ObservableCollection<SubmitFileRow> Files { get; }

    public bool HasNeedsResolve => Files.Any(file => file.NeedsResolve);

    [RelayCommand]
    private void Submit() => Close(new SubmitRequest(Description));

    [RelayCommand]
    private void Cancel() => Close(null);
}
