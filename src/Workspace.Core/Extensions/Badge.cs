namespace Workspace.Core.Extensions;

/// <summary>A badge to render on a changelist card or document header.</summary>
public sealed record Badge(string Text, string Color, string? Url);
