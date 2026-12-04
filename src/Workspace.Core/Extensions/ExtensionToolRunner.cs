using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Util;

namespace Workspace.Core.Extensions;

/// <summary>
/// Runs extension tools in the Background lane (shown in the operations popup, cancellable). Output lines go to the
/// log panel; on exit the tool's <c>refreshOnExit</c> scopes are published. Like P4V, the tool gets P4PORT, P4USER,
/// P4CLIENT and P4CHARSET of the current connection, so a p4 call inside it targets the same server.
/// </summary>
public sealed partial class ExtensionToolRunner(
    IOperationQueue queue,
    P4CommandLogSink log,
    IChangeNotifier notifier,
    IOptionsMonitor<P4Options> options,
    TimeProvider time,
    ILogger<ExtensionToolRunner> logger)
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <returns>The tool's exit code.</returns>
    /// <exception cref="InvalidOperationException">The tool is disabled for this selection, or could not be started.</exception>
    /// <exception cref="OperationCanceledException">Cancelled; the process tree was killed.</exception>
    public Task<int> RunAsync(ExtensionManifest extension, ExtensionTool tool, ToolSelection selection, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(selection);
        var expansion = ToolArgumentExpander.Expand(tool, selection);
        if (!expansion.IsEnabled)
        {
            throw new InvalidOperationException(expansion.DisabledReason);
        }

        return queue.RunAsync(tool.Label, OperationLane.Background,
                              op => RunProcessAsync(extension, tool, selection, expansion, op.CancellationToken), ct, showInUi: true);
    }

    /// <summary>
    /// The command to start: a relative exe found in the extension folder wins over PATH (on Windows also with
    /// .exe/.cmd/.bat added). A script there without the execute bit, e.g. copied from Windows, runs through /bin/sh.
    /// </summary>
    public static IReadOnlyList<string> ResolveCommand(string executable, IReadOnlyList<string> arguments, string? extensionDirectory)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        var local = FindInExtension(executable, extensionDirectory);
        if (local is null)
        {
            return [executable, .. arguments];
        }

        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(local) & UnixFileMode.UserExecute) == 0)
        {
            return ["/bin/sh", local, .. arguments];
        }

        return [local, .. arguments];
    }

    private async Task<int> RunProcessAsync(ExtensionManifest extension, ExtensionTool tool, ToolSelection selection,
                                            ToolExpansion expansion, CancellationToken ct)
    {
        var startInfo = PlatformShell.CreateStartInfo(ResolveCommand(expansion.Executable, expansion.Arguments, extension.Directory));
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Utf8NoBom;
        startInfo.StandardErrorEncoding = Utf8NoBom;
        startInfo.WorkingDirectory = expansion.WorkingDirectory ?? DefaultWorkingDirectory(extension, selection);
        SetEnvironment(startInfo, selection);

        log.Write(P4LogEntryKind.ToolStatus, $"{tool.Label}: {expansion.CommandLine}");
        LogStarting(logger, tool.Id, expansion.CommandLine);
        var startTime = time.GetTimestamp();
        var hasStarted = false;
        using var process = new Process { StartInfo = startInfo };
        try
        {
            try
            {
                process.Start();
                hasStarted = true;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                log.Write(P4LogEntryKind.ToolError, $"{tool.Label}: could not start {expansion.Executable}: {e.Message}");
                throw new InvalidOperationException($"Could not start {expansion.Executable}: {e.Message}", e);
            }

            // Closed at once, so a tool that reads stdin cannot hang the lane.
            process.StandardInput.Close();
            using var kill = ct.Register(static state => TryKill((Process)state!), process);
            var stdout = PumpAsync(process.StandardOutput, P4LogEntryKind.ToolOutput);
            var stderr = PumpAsync(process.StandardError, P4LogEntryKind.ToolError);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);

            var exitCode = process.ExitCode;
            var elapsed = time.GetElapsedTime(startTime).TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);
            log.Write(P4LogEntryKind.ToolStatus, $"{tool.Label} exited with code {exitCode} ({elapsed} ms)", exitCode);
            return exitCode;
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            log.Write(P4LogEntryKind.ToolStatus, $"{tool.Label} was cancelled", -1);
            throw;
        }
        finally
        {
            if (hasStarted)
            {
                PublishRefresh(tool, selection);
            }
        }
    }

    private async Task PumpAsync(StreamReader reader, P4LogEntryKind kind)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                log.Write(kind, line);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The process was killed mid-line.
        }
    }

    private void PublishRefresh(ExtensionTool tool, ToolSelection selection)
    {
        foreach (var refresh in tool.RefreshOnExit)
        {
            ChangeScope? scope = refresh switch
            {
                ToolRefresh.Pending => new ChangeScope.Pending(),
                ToolRefresh.Submitted => new ChangeScope.Submitted(),
                ToolRefresh.Have => new ChangeScope.Have(),
                ToolRefresh.Files when selection.DepotPaths.Count > 0 => new ChangeScope.Files(selection.DepotPaths),
                _ => null,
            };
            if (scope is not null)
            {
                notifier.Publish(scope);
            }
        }
    }

    private void SetEnvironment(ProcessStartInfo startInfo, ToolSelection selection)
    {
        foreach (var (key, value) in options.CurrentValue.Environment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(key);
            }
            else
            {
                startInfo.Environment[key] = value;
            }
        }

        startInfo.Environment["P4PORT"] = selection.Port;
        startInfo.Environment["P4USER"] = selection.User;
        Set(startInfo, "P4CLIENT", selection.Client);
        Set(startInfo, "P4CHARSET", selection.Charset);

        static void Set(ProcessStartInfo startInfo, string key, string? value)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(key);
            }
            else
            {
                startInfo.Environment[key] = value;
            }
        }
    }

    private static string DefaultWorkingDirectory(ExtensionManifest extension, ToolSelection selection) =>
        new[] { extension.Directory, selection.Root }.FirstOrDefault(Directory.Exists) ?? Environment.CurrentDirectory;

    private static string? FindInExtension(string executable, string? extensionDirectory)
    {
        if (extensionDirectory is null || Path.IsPathRooted(executable))
        {
            return null;
        }

        var candidate = Path.GetFullPath(Path.Combine(extensionDirectory, executable));

        // Windows cannot start an extensionless file, e.g. the Unix script shipped beside a .cmd.
        if (OperatingSystem.IsWindows() && !Path.HasExtension(candidate))
        {
            return new[] { ".exe", ".cmd", ".bat" }.Select(extension => candidate + extension).FirstOrDefault(File.Exists);
        }

        return File.Exists(candidate) ? candidate : null;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Not started, or already gone.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Running extension tool {ToolId}: {CommandLine}")]
    private static partial void LogStarting(ILogger logger, string toolId, string commandLine);
}
