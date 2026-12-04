using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Models;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Picks a pending changelist for an action; "New..." returns <see cref="NewChange"/>.</summary>
public sealed partial class ChangelistPickerDialogViewModel : DialogViewModel<int>
{
    /// <summary>The result that asks the caller to create a changelist.</summary>
    public const int NewChange = -1;

    public ChangelistPickerDialogViewModel(string title, IReadOnlyList<ChangelistSummary> choices, bool allowNew)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(choices);
        DialogTitle = title;
        AllowNew = allowNew;
        Choices = [.. choices.Select(change => new ChangelistChoiceViewModel(change))];
        Selected = Choices.FirstOrDefault();
    }

    public override string Title => DialogTitle;

    public string DialogTitle { get; }

    public bool AllowNew { get; }

    public IReadOnlyList<ChangelistChoiceViewModel> Choices { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    public partial ChangelistChoiceViewModel? Selected { get; set; }

    /// <summary>True when the user picked a changelist (or New); false when the dialog was cancelled or closed.</summary>
    public bool Chosen { get; private set; }

    public bool IsEmpty => Choices.Count == 0;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        Chosen = true;
        Close(Selected!.Change.Number);
    }

    [RelayCommand]
    private void CreateNew()
    {
        Chosen = true;
        Close(NewChange);
    }

    [RelayCommand]
    private void Cancel() => Close(0);

    private bool HasSelection() => Selected is not null;
}

/// <summary>One row of the changelist picker.</summary>
public sealed class ChangelistChoiceViewModel(ChangelistSummary change)
{
    public ChangelistSummary Change { get; } = change;

    public bool IsDefault => Change.Number == 0;

    public string NumberText => IsDefault ? "default" : Change.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Description => string.IsNullOrWhiteSpace(Change.Description) ? "No description" : Change.Description;

    public string Detail => $"{Change.User} - {Change.Client}";
}
