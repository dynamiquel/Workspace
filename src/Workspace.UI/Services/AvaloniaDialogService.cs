using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Workspace.Core.Models;
using Workspace.UI.Views.Dialogs;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Services;

namespace Workspace.UI.Services;

/// <summary>Shows dialog ViewModels in a modal <see cref="DialogWindow"/> owned by the topmost open window.</summary>
public sealed class AvaloniaDialogService : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false) =>
        await ShowAsync<bool>(new MessageDialogViewModel(title, message, confirmText, "Cancel", destructive));

    public Task<string?> PromptTextAsync(string title, string label, string initial = "", bool multiline = false) =>
        ShowAsync<string>(new PromptDialogViewModel(title, label, initial, multiline));

    public Task<string?> PromptPasswordAsync(string title, string message) =>
        ShowAsync<string>(new PromptDialogViewModel(title, message, password: true));

    public Task ShowErrorAsync(string title, string message) =>
        ShowAsync<bool>(new MessageDialogViewModel(title, message, "OK", cancelText: null, isError: true));

    public async Task<int?> PickChangelistAsync(string title, IReadOnlyList<ChangelistSummary> choices, bool allowNew)
    {
        var dialog = new ChangelistPickerDialogViewModel(title, choices, allowNew);
        var result = await ShowAsync<int>(dialog);
        return dialog.Chosen ? result : null;
    }

    public async Task<TResult?> ShowAsync<TResult>(object dialogViewModel)
    {
        if (dialogViewModel is not DialogViewModel<TResult> dialog)
        {
            throw new ArgumentException($"{dialogViewModel.GetType().Name} is not a DialogViewModel<{typeof(TResult).Name}>.", nameof(dialogViewModel));
        }

        var window = new DialogWindow(dialog);
        var owner = TopmostWindow();
        if (owner is not null)
        {
            await window.ShowDialog(owner);
        }
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Show();
            await closed.Task;
        }

        return dialog.Result;
    }

    private static Window? TopmostWindow()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        return desktop.Windows.LastOrDefault(w => w.IsVisible && w is DialogWindow) ?? (desktop.MainWindow is { IsVisible: true } main ? main : null);
    }
}
