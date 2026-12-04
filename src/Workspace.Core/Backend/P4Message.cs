namespace Workspace.Core.Backend;

/// <summary>An info, warning or error line from p4. <paramref name="Generic"/> is p4's error category code.</summary>
public sealed record P4Message(P4Severity Severity, string Text, int? Generic);
