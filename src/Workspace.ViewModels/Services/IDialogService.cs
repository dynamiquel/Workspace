using Workspace.Core.Models;

namespace Workspace.ViewModels.Services;

/// <summary>Modal dialogs. Call on the UI thread.</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false);
    Task<string?> PromptTextAsync(string title, string label, string initial = "", bool multiline = false);
    Task<string?> PromptPasswordAsync(string title, string message);
    Task ShowErrorAsync(string title, string message);
    Task<int?> PickChangelistAsync(string title, IReadOnlyList<ChangelistSummary> choices, bool allowNew);

    /// <summary>Shows a dialog ViewModel (an <c>IDialogViewModel</c>); its view is resolved by the ViewLocator.</summary>
    Task<TResult?> ShowAsync<TResult>(object dialogViewModel);
}
