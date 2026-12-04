namespace Workspace.Core.Mapping;

/// <summary>View line modifiers: none, <c>-</c>, <c>+</c>. Ditto lines (<c>&amp;</c>) map files too, so they parse as Overlay.</summary>
public enum MappingType { Include, Exclude, Overlay }
