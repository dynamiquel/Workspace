using System.Diagnostics;
using System.Globalization;
using Workspace.Core.Util;

namespace Workspace.Core.Tests.Util;

public sealed class TempDirectoriesTests
{
    [Fact]
    public void Prepare_DeletesFoldersOfExitedProcessesAndCreatesOwn()
    {
        var root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "data-" + Guid.NewGuid().ToString("N")[..12]);
        var paths = AppPaths.Create(root);
        var parent = Path.GetDirectoryName(paths.TempDirectory)!;
        var exited = Path.Combine(parent, ExitedProcessId().ToString(CultureInfo.InvariantCulture));
        var unrelated = Path.Combine(parent, "not-a-pid-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(exited, "sub"));
        Directory.CreateDirectory(unrelated);

        try
        {
            TempDirectories.Prepare(paths);

            Assert.False(Directory.Exists(exited));
            Assert.True(Directory.Exists(paths.TempDirectory));
            Assert.True(Directory.Exists(unrelated));

            TempDirectories.DeleteOwn(paths);
            Assert.False(Directory.Exists(paths.TempDirectory));
        }
        finally
        {
            Directory.Delete(unrelated, recursive: true);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static int ExitedProcessId()
    {
        var startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", "/c exit 0")
            : new ProcessStartInfo("/bin/sh", "-c true");
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        using var process = Process.Start(startInfo)!;
        process.WaitForExit();
        return process.Id;
    }
}
