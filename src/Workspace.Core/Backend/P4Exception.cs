namespace Workspace.Core.Backend;

public sealed class P4Exception(P4ErrorKind kind, string message, P4Command? command = null) : Exception(message)
{
    public P4ErrorKind Kind { get; } = kind;

    public P4Command? Command { get; } = command;
}
