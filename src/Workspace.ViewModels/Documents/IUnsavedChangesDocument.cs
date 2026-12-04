namespace Workspace.ViewModels.Documents;

/// <summary>A document holding edits that closing would lose; <see cref="DocumentsViewModel.Close"/> asks first.</summary>
public interface IUnsavedChangesDocument
{
    bool HasUnsavedChanges { get; }

    /// <summary>Asks the user. True when the document may close and its edits be dropped.</summary>
    Task<bool> ConfirmCloseAsync();
}
