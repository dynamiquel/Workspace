using System.Diagnostics;
using System.Globalization;

namespace Workspace.Core.Util;

/// <summary>Per-process temp folders (<see cref="AppPaths.TempDirectory"/>). Blocking; call off the UI thread.</summary>
public static class TempDirectories
{
    /// <summary>Deletes the temp folders of Workspace processes that are no longer running, then creates ours.</summary>
    public static void Prepare(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var parent = Path.GetDirectoryName(paths.TempDirectory)!;
        if (Directory.Exists(parent))
        {
            foreach (var directory in Directory.EnumerateDirectories(parent))
            {
                if (int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                    && pid != Environment.ProcessId
                    && !IsRunning(pid))
                {
                    TryDelete(directory);
                }
            }
        }

        Directory.CreateDirectory(paths.TempDirectory);
    }

    /// <summary>Deletes this process's temp folder. Called on exit.</summary>
    public static void DeleteOwn(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        TryDelete(paths.TempDirectory);
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A file may still be open (e.g. in an external diff tool); the next start retries.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
