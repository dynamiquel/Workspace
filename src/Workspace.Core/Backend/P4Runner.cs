using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Settings;
using Workspace.Core.Util;

namespace Workspace.Core.Backend;

/// <summary>
/// Runs the p4 CLI. Stdout is parsed line by line as it arrives; stderr becomes Failed messages after the
/// process exits. LoginRequired / ConnectFailed / TrustRequired throw as soon as the message is read,
/// and the process is killed. Never retries: every process is a server connection, and all of them pass
/// one app-wide <see cref="P4CommandGate"/> (<see cref="P4Options.MaxConcurrentCommands"/>, <see cref="P4Options.MaxCommandsPerSecond"/>).
/// Register as a singleton; a second instance would get its own gate.
/// </summary>
public sealed partial class P4Runner(
    IOptionsMonitor<P4Options> options,
    IP4CommandLog commandLog,
    TimeProvider time,
    ILogger<P4Runner> logger) : IP4Runner, IP4VersionProbe
{
    private const string Redacted = "<redacted>";
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string ClientVersion = typeof(P4Runner).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    private static readonly TimeSpan ThrottleWarningInterval = TimeSpan.FromSeconds(10);
    private static long s_lastId;

    private readonly P4CommandGate _gate = new(
        Math.Clamp(options.CurrentValue.MaxConcurrentCommands, 1, P4Options.MaxConcurrentCommandsLimit),
        Math.Clamp(options.CurrentValue.MaxCommandsPerSecond, 1, P4Options.MaxCommandsPerSecondLimit),
        time);

    private long _lastThrottleWarning = long.MinValue;

    public IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, CancellationToken ct) =>
        ExecuteAsync(ctx, cmd, rawText: null, new Execution(), ct);

    public async Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true)
    {
        var records = new List<P4Record>();
        var messages = new List<P4Message>();
        var rawText = cmd.Tagged ? null : new StringBuilder();
        var execution = new Execution();

        await foreach (var output in ExecuteAsync(ctx, cmd, rawText, execution, ct).ConfigureAwait(false))
        {
            switch (output)
            {
                case P4RecordOutput record:
                    records.Add(record.Record);
                    break;
                case P4MessageOutput message:
                    messages.Add(message.Message);
                    break;
            }
        }

        var result = new P4Result(records, messages, execution.ExitCode, rawText?.ToString() ?? "");
        if (throwOnError && result.HasErrors)
        {
            throw new P4Exception(P4ErrorKind.Generic, string.Join("\n", result.Errors.Select(e => e.Text)), Redact(cmd));
        }

        return result;
    }

    // rawText != null: untagged, stdout is collected verbatim instead of being parsed.
    private async IAsyncEnumerable<P4Output> ExecuteAsync(
        P4Context ctx,
        P4Command cmd,
        StringBuilder? rawText,
        Execution execution,
        [EnumeratorCancellation] CancellationToken ct)
    {
        UiThreadGuard.AssertNotUiThread();
        if (cmd.StdinText is not null && cmd.FileArgsViaStdin is not null)
        {
            throw new ArgumentException("A command cannot use both StdinText and FileArgsViaStdin.", nameof(cmd));
        }

        var id = Interlocked.Increment(ref s_lastId);
        var records = 0;
        var errors = new List<P4Message>();
        var redacted = Redact(cmd);
        var startInfo = CreateStartInfo(ctx, cmd);
        var commandText = cmd.Name + (cmd.Args.Count > 0 ? " " + string.Join(' ', cmd.Args) : "");

        var delayed = await _gate.EnterAsync(ct).ConfigureAwait(false);
        var stopwatch = Stopwatch.StartNew();
        var lastProgress = time.GetTimestamp();
        using var process = new Process { StartInfo = startInfo };
        Task<string>? stderrTask = null;
        Task? stdinTask = null;
        try
        {
            if (delayed > TimeSpan.Zero)
            {
                WarnThrottled(commandText, delayed);
            }

            commandLog.Started(id, ctx, redacted);
            LogStarted(logger, id, commandText);
            Start(process, redacted);
            SetPriority(process, cmd.Priority);
            using var killOnCancel = ct.Register(static state => TryKill((Process)state!), process);

            stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
            stdinTask = WriteStdinAsync(process, cmd);

            if (rawText is not null)
            {
                rawText.Append(await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false));
            }
            else
            {
                while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    var output = P4OutputParser.ParseTaggedLine(line);
                    if (output is P4MessageOutput { Message: var message })
                    {
                        ThrowIfFatal(message, redacted);
                        if (message.Severity >= P4Severity.Failed)
                        {
                            errors.Add(message);
                        }
                    }
                    else if (output is P4RecordOutput)
                    {
                        records++;
                        var now = time.GetTimestamp();
                        if (records == 1 || time.GetElapsedTime(lastProgress, now) >= ProgressInterval)
                        {
                            lastProgress = now;
                            commandLog.Progress(id, records);
                        }
                    }

                    if (output is not null)
                    {
                        yield return output;
                    }
                }
            }

            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            await stdinTask.ConfigureAwait(false);

            foreach (var message in P4OutputParser.ParseStderr(await stderrTask.ConfigureAwait(false)))
            {
                ThrowIfFatal(message, redacted);
                errors.Add(message);
                yield return new P4MessageOutput(message);
            }

            execution.ExitCode = process.ExitCode;
        }
        finally
        {
            // Covers cancellation, fatal errors and consumers that stop enumerating early.
            TryKill(process);
            _gate.Exit();
            Observe(stderrTask);
            Observe(stdinTask);
            commandLog.Finished(id, stopwatch.Elapsed, records, execution.ExitCode, errors);
            LogFinished(logger, id, stopwatch.ElapsedMilliseconds, execution.ExitCode, records, errors.Count);
        }
    }

    /// <summary>
    /// Runs <c>p4 -V</c> for a candidate path. It is a local check, not a server connection, so it does not
    /// pass the connection gate; it still starts the process from this one place.
    /// </summary>
    public async Task<string> GetVersionAsync(string p4Path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(p4Path);
        UiThreadGuard.AssertNotUiThread();

        var startInfo = new ProcessStartInfo(p4Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        startInfo.ArgumentList.Add("-V");

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new P4Exception(P4ErrorKind.Generic, $"Could not start p4 ({p4Path}): {e.Message}");
        }

        using var killOnCancel = ct.Register(static state => TryKill((Process)state!), process);
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            var message = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new P4Exception(P4ErrorKind.Generic, $"p4 -V exited with code {process.ExitCode}: {message.Trim()}");
        }

        return stdout.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            ?? "p4";
    }

    // One warning per interval: a flood of throttled commands is a bug worth seeing, not worth a log line each.
    private void WarnThrottled(string commandText, TimeSpan delayed)
    {
        var now = time.GetTimestamp();
        var last = Interlocked.Read(ref _lastThrottleWarning);
        if ((last == long.MinValue || time.GetElapsedTime(last, now) >= ThrottleWarningInterval)
            && Interlocked.CompareExchange(ref _lastThrottleWarning, now, last) == last)
        {
            LogThrottled(logger, commandText, (long)delayed.TotalMilliseconds, options.CurrentValue.MaxCommandsPerSecond);
        }
    }

    private ProcessStartInfo CreateStartInfo(P4Context ctx, P4Command cmd)
    {
        var current = options.CurrentValue;
        var startInfo = new ProcessStartInfo(current.P4Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };

        foreach (var (key, value) in current.Environment)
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

        var args = startInfo.ArgumentList;
        args.Add("-p");
        args.Add(ctx.Port);
        args.Add("-u");
        args.Add(ctx.User);
        if (cmd.UseClient && ctx.Client is not null)
        {
            args.Add("-c");
            args.Add(ctx.Client);
        }

        if (ctx.Charset is not null)
        {
            args.Add("-C");
            args.Add(ctx.Charset);
        }

        if (cmd.Directory is not null)
        {
            args.Add("-d");
            args.Add(cmd.Directory);
        }

        args.Add("-zprog=Workspace");
        args.Add("-zversion=" + ClientVersion);
        if (cmd.Tagged)
        {
            args.Add("-ztag");
            args.Add("-Mj");
        }

        if (cmd.FileArgsViaStdin is not null)
        {
            args.Add("-x");
            args.Add("-");
        }

        args.Add(cmd.Name);
        foreach (var arg in cmd.Args)
        {
            args.Add(arg);
        }

        return startInfo;
    }

    private static void Start(Process process, P4Command cmd)
    {
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new P4Exception(P4ErrorKind.Generic, $"Could not start p4 ({process.StartInfo.FileName}): {e.Message}", cmd);
        }
    }

    private static void SetPriority(Process process, P4Priority priority)
    {
        if (priority != P4Priority.Background)
        {
            return;
        }

        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // Priority is best effort; the process may already have exited.
        }
    }

    // Always closes stdin, so p4 never waits on a prompt.
    private static async Task WriteStdinAsync(Process process, P4Command cmd)
    {
        try
        {
            var writer = process.StandardInput;
            if (cmd.StdinText is not null)
            {
                await writer.WriteAsync(cmd.StdinText).ConfigureAwait(false);
            }
            else if (cmd.FileArgsViaStdin is not null)
            {
                foreach (var file in cmd.FileArgsViaStdin)
                {
                    await writer.WriteAsync(file).ConfigureAwait(false);
                    await writer.WriteAsync('\n').ConfigureAwait(false);
                }
            }

            writer.Close();
        }
        catch (IOException)
        {
            // p4 exited before reading all of stdin (e.g. connect failure); its output explains why.
        }
    }

    private static void ThrowIfFatal(P4Message message, P4Command cmd)
    {
        if (P4OutputParser.Classify(message) is { } kind)
        {
            throw new P4Exception(kind, message.Text, cmd);
        }
    }

    private static P4Command Redact(P4Command cmd) =>
        cmd.StdinText is not null && cmd.Name is "login" or "passwd" ? cmd with { StdinText = Redacted } : cmd;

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

    private static void Observe(Task? task) =>
        task?.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    [LoggerMessage(Level = LogLevel.Debug, Message = "p4 #{Id} started: {Command}")]
    private static partial void LogStarted(ILogger logger, long id, string command);

    [LoggerMessage(Level = LogLevel.Warning, Message = "p4 commands are arriving faster than {PerSecond}/s; delayed '{Command}' by {Milliseconds} ms. Something may be issuing too many commands")]
    private static partial void LogThrottled(ILogger logger, string command, long milliseconds, int perSecond);

    [LoggerMessage(Level = LogLevel.Debug, Message = "p4 #{Id} finished in {Milliseconds} ms, exit {ExitCode}, {Records} records, {Errors} errors")]
    private static partial void LogFinished(ILogger logger, long id, long milliseconds, int exitCode, int records, int errors);

    private sealed class Execution
    {
        public int ExitCode { get; set; } = -1;
    }
}
