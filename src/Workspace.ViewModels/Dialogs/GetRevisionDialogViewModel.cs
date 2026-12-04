using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Asks which revision of a file to sync.</summary>
public sealed partial class GetRevisionDialogViewModel : DialogViewModel<int>
{
    public GetRevisionDialogViewModel(string fileName, int? headRev)
    {
        FileName = fileName;
        HeadRev = headRev;
        Revision = headRev?.ToString(CultureInfo.InvariantCulture) ?? "1";
    }

    public override string Title => "Get revision";

    public string FileName { get; }

    public int? HeadRev { get; }

    public string Explanation => HeadRev is { } head
        ? $"Enter a revision from 1 to {head.ToString(CultureInfo.InvariantCulture)}."
        : "Enter the revision number to sync.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GetCommand))]
    public partial string Revision { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    partial void OnRevisionChanged(string value) => Error = null;

    [RelayCommand(CanExecute = nameof(HasText))]
    private void Get()
    {
        if (!int.TryParse(Revision.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) || revision < 1)
        {
            Error = "Enter a positive revision number.";
            return;
        }

        if (HeadRev is { } head && revision > head)
        {
            Error = $"The head revision is {head.ToString(CultureInfo.InvariantCulture)}.";
            return;
        }

        Close(revision);
    }

    [RelayCommand]
    private void Cancel() => Close(0);

    private bool HasText() => !string.IsNullOrWhiteSpace(Revision);
}
