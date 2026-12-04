using Workspace.Core.Models;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>Answers <see cref="ShowAsync{TResult}"/> with <see cref="Respond"/>, which gets the dialog ViewModel.</summary>
internal sealed class ScriptedDialogService : IDialogService
{
    public List<object> Shown { get; } = [];

    public Func<object, object?> Respond { get; set; } = _ => null;

    /// <summary>The answer to every confirmation.</summary>
    public bool Confirm { get; set; } = true;

    public List<string> Confirmations { get; } = [];

    public List<(string Title, string Message)> Errors { get; } = [];

    public int? ChangelistPick { get; set; }

    public List<IReadOnlyList<ChangelistSummary>> ChangelistChoices { get; } = [];

    public string? PromptText { get; set; }

    public List<(string Title, string Label, bool Multiline)> Prompts { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false)
    {
        Confirmations.Add(message);
        return Task.FromResult(Confirm);
    }

    public Task<string?> PromptTextAsync(string title, string label, string initial = "", bool multiline = false)
    {
        Prompts.Add((title, label, multiline));
        return Task.FromResult(PromptText);
    }

    public Task<string?> PromptPasswordAsync(string title, string message) => throw new NotSupportedException();

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<int?> PickChangelistAsync(string title, IReadOnlyList<ChangelistSummary> choices, bool allowNew)
    {
        ChangelistChoices.Add(choices);
        return Task.FromResult(ChangelistPick);
    }

    public Task<TResult?> ShowAsync<TResult>(object dialogViewModel)
    {
        Shown.Add(dialogViewModel);
        return Task.FromResult((TResult?)Respond(dialogViewModel));
    }
}
