using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Asks for one line (or block) of text. Result is null when cancelled.</summary>
public sealed partial class PromptDialogViewModel : DialogViewModel<string>
{
    public PromptDialogViewModel(string title, string label, string initial = "", bool multiline = false, bool password = false)
    {
        Title = title;
        Label = label;
        Text = initial;
        IsMultiline = multiline;
        IsPassword = password;
    }

    public override string Title { get; }

    public string Label { get; }

    public bool IsMultiline { get; }

    public bool IsPassword { get; }

    public bool IsSingleLine => !IsMultiline;

    [ObservableProperty]
    public partial string Text { get; set; }

    [RelayCommand]
    private void Accept() => Close(Text);

    [RelayCommand]
    private void Cancel() => Close(null);
}
