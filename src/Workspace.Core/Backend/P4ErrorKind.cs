namespace Workspace.Core.Backend;

public enum P4ErrorKind
{
    Generic,
    LoginRequired,
    ConnectFailed,
    TrustRequired,
    ParseError,
    Cancelled,
}
