namespace Workspace.Core.Models;

/// <summary>A local change reconcile reports.</summary>
public sealed record ReconcileEntry(string DepotPath, string? ClientPath, string? LocalPath, string Action, string? Type, int? WorkRev);
