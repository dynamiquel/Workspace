namespace Workspace.Core.Mapping;

/// <param name="DepotPattern">Without the modifier and quotes.</param>
/// <param name="ClientPattern">Without quotes.</param>
public sealed record ViewLine(MappingType Type, string DepotPattern, string ClientPattern);
