namespace Workspace.Core.Operations;

/// <summary><paramref name="Fraction"/> is 0..1, or null when indeterminate.</summary>
public sealed record OperationProgress(double? Fraction, string? Detail);
