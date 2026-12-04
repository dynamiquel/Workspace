using System.Diagnostics;

namespace Workspace.Core.Util;

/// <summary>Debug check that blocking work never runs on the UI thread. The UI sets the predicate at startup.</summary>
public static class UiThreadGuard
{
    public static Func<bool>? IsUiThread { get; set; }

    [Conditional("DEBUG")]
    public static void AssertNotUiThread() =>
        Debug.Assert(IsUiThread?.Invoke() != true, "Blocking work (p4, file or database I/O) started on the UI thread.");
}
