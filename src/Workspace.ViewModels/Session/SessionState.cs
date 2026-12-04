namespace Workspace.ViewModels.Session;

public enum SessionState
{
    /// <summary>No connection chosen yet, or the Connection dialog was cancelled.</summary>
    Disconnected,
    Connecting,
    Ready,
    /// <summary>The last connect failed; the error is shown with Retry. There is no automatic reconnect.</summary>
    Failed,
}
