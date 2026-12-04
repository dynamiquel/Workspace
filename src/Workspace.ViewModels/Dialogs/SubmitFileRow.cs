namespace Workspace.ViewModels.Dialogs;

/// <summary>One file listed in the submit dialog.</summary>
public sealed record SubmitFileRow(string DepotPath, string Action, bool NeedsResolve);
