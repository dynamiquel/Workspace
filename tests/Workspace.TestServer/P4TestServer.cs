using System.Diagnostics;
using System.Text;

namespace Workspace.TestServer;

/// <summary>
/// A throwaway p4d on a free localhost port, rooted in a temp folder. Talks to it through the p4 CLI
/// directly so it can be used to test P4Runner. Dispose stops the server and deletes the folder.
/// </summary>
public sealed class P4TestServer : IAsyncDisposable
{
    public const string DefaultUser = "tester";
    public const string DefaultPassword = "Workspace-Test-1";
    public const string DefaultClient = "tester-dev";

    private const string TemporaryPassword = "Workspace-Temp-1";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(60);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Process _p4d;
    private readonly StringBuilder _p4dOutput = new();
    private bool _stopped;

    private P4TestServer(string rootDirectory, int port, bool ssl, string p4Path, Process p4d)
    {
        RootDirectory = rootDirectory;
        Port = (ssl ? "ssl:" : "") + $"localhost:{port}";
        IsSsl = ssl;
        P4Path = p4Path;
        _p4d = p4d;
        P4Environment = BuildEnvironment(rootDirectory);
    }

    /// <summary>Temp folder holding the server root, client roots, tickets and trust files.</summary>
    public string RootDirectory { get; }

    public string ServerRoot => Path.Combine(RootDirectory, "server");

    public string Port { get; }

    public bool IsSsl { get; }

    /// <summary>
    /// Environment changes applied to every p4 process (null = remove). Hand these to P4Runner so it uses
    /// this server's tickets and trust files and ignores the user's own P4 settings.
    /// </summary>
    public IReadOnlyDictionary<string, string?> P4Environment { get; }

    public string User => DefaultUser;

    public string Password => DefaultPassword;

    /// <summary>The main test client. Created by <see cref="SeedData"/>, not by <see cref="StartAsync"/>.</summary>
    public string ClientName => DefaultClient;

    public string ClientRoot => Path.Combine(RootDirectory, "ws-dev");

    public string P4Path { get; }

    public bool IsRunning => !_stopped && !_p4d.HasExited;

    /// <summary>
    /// Starts p4d, waits until it answers, and logs in <see cref="DefaultUser"/> as super user.
    /// With <paramref name="ssl"/> the port is <c>ssl:localhost:N</c> with a generated certificate, already trusted.
    /// </summary>
    public static async Task<P4TestServer> StartAsync(CancellationToken ct = default, bool ssl = false)
    {
        var p4dPath = TestTools.FindP4d() ?? throw new InvalidOperationException(TestTools.MissingBinariesReason);
        var p4Path = TestTools.FindP4() ?? throw new InvalidOperationException(TestTools.MissingBinariesReason);

        var rootDirectory = Path.Combine(Path.GetTempPath(), "WorkspaceTests", Guid.NewGuid().ToString("N")[..12]);
        var port = TestTools.FindFreePort();

        var startInfo = new ProcessStartInfo(p4dPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        var server = new P4TestServer(rootDirectory, port, ssl, p4Path, new Process { StartInfo = startInfo });
        Directory.CreateDirectory(server.ServerRoot);
        Directory.CreateDirectory(server.ClientRoot);

        startInfo.WorkingDirectory = server.ServerRoot;
        foreach (var arg in new[] { "-r", server.ServerRoot, "-p", server.Port, "-L", "log", "-J", "off" })
        {
            startInfo.ArgumentList.Add(arg);
        }

        server.IsolateEnvironment(startInfo.Environment);

        try
        {
            if (ssl)
            {
                await server.CreateSslCertificateAsync(p4dPath, startInfo.Environment, ct);
            }

            server.StartP4d();
            await server.WaitUntilReadyAsync(ct);
            await server.SetInitialPasswordAsync(DefaultUser, ct);
            await server.LoginAsync(DefaultUser, ct);
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }

        return server;
    }

    /// <summary>
    /// Runs <c>p4 -p Port -u user -c client args...</c> with an isolated environment. Global flags such as
    /// <c>-ztag -Mj</c> go at the start of <paramref name="args"/>. Throws when p4 exits non-zero unless
    /// <paramref name="check"/> is false.
    /// </summary>
    public async Task<P4CliResult> RunP4Async(
        IEnumerable<string> args,
        string? stdin = null,
        string? user = null,
        string? client = null,
        bool check = true,
        CancellationToken ct = default,
        string? port = null)
    {
        var startInfo = new ProcessStartInfo(P4Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
            WorkingDirectory = Directory.Exists(ClientRoot) ? ClientRoot : RootDirectory,
        };

        foreach (var arg in new[] { "-p", port ?? Port, "-u", user ?? User, "-c", client ?? ClientName })
        {
            startInfo.ArgumentList.Add(arg);
        }

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        IsolateEnvironment(startInfo.Environment);
        var commandLine = "p4 " + string.Join(' ', startInfo.ArgumentList);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CommandTimeout);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start {commandLine}");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

        // Always close stdin, so a password prompt sees EOF instead of hanging the test.
        if (stdin is not null)
        {
            await process.StandardInput.WriteAsync(stdin.AsMemory(), timeout.Token);
        }

        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var result = new P4CliResult(commandLine, process.ExitCode, await stdoutTask, await stderrTask);
        if (check && result.ExitCode != 0)
        {
            throw new InvalidOperationException("p4 command failed: " + result);
        }

        return result;
    }

    /// <summary>Creates a user with <see cref="DefaultPassword"/> (as super user) and logs it in.</summary>
    public async Task CreateUserAsync(string user, CancellationToken ct = default)
    {
        var spec = await RunP4Async(["user", "-f", "-o", user], ct: ct);
        await RunP4Async(["user", "-f", "-i"], stdin: spec.Stdout, ct: ct);

        // A password set by a super user is expired, so the user changes it once before logging in.
        await RunP4Async(["passwd", user], stdin: $"{TemporaryPassword}\n{TemporaryPassword}\n", ct: ct);
        await RunP4Async(["passwd"], stdin: $"{TemporaryPassword}\n{DefaultPassword}\n{DefaultPassword}\n", user: user, ct: ct);
        await LoginAsync(user, ct);
    }

    public Task LoginAsync(string user, CancellationToken ct = default) =>
        RunP4Async(["login"], stdin: DefaultPassword + "\n", user: user, ct: ct);

    public async ValueTask DisposeAsync()
    {
        if (!_stopped)
        {
            await StopP4dAsync();
            _stopped = true;
            _p4d.Dispose();
        }

        await DeleteDirectoryAsync(RootDirectory);
    }

    private void StartP4d()
    {
        _p4d.OutputDataReceived += (_, e) => AppendP4dOutput(e.Data);
        _p4d.ErrorDataReceived += (_, e) => AppendP4dOutput(e.Data);
        _p4d.Start();
        _p4d.BeginOutputReadLine();
        _p4d.BeginErrorReadLine();
    }

    private void AppendP4dOutput(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_p4dOutput)
        {
            _p4dOutput.AppendLine(line);
        }
    }

    private async Task WaitUntilReadyAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + StartTimeout;
        while (true)
        {
            if (_p4d.HasExited)
            {
                throw new InvalidOperationException($"p4d exited with code {_p4d.ExitCode}: {P4dOutput()}");
            }

            if (IsSsl)
            {
                await RunP4Async(["trust", "-y", "-f"], check: false, ct: ct);
            }

            var info = await RunP4Async(["info"], check: false, ct: ct);
            if (info.ExitCode == 0)
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"p4d did not answer within {StartTimeout.TotalSeconds} s. Last: {info}. p4d: {P4dOutput()}");
            }

            await Task.Delay(100, ct);
        }
    }

    // A new server lets any user set a first password without the old one.
    private Task SetInitialPasswordAsync(string user, CancellationToken ct) =>
        RunP4Async(["passwd"], stdin: $"{DefaultPassword}\n{DefaultPassword}\n", user: user, ct: ct);

    private async Task StopP4dAsync()
    {
        if (!_p4d.HasExited)
        {
            try
            {
                using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await RunP4Async(["admin", "stop"], check: false, ct: stopTimeout.Token);
                await _p4d.WaitForExitAsync(stopTimeout.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
            {
                // Fall through to the kill below.
            }
        }

        if (!_p4d.HasExited)
        {
            _p4d.Kill(entireProcessTree: true);
            await _p4d.WaitForExitAsync();
        }
    }

    private string P4dOutput()
    {
        lock (_p4dOutput)
        {
            return _p4dOutput.ToString();
        }
    }

    // Keep the user's own P4 settings (P4CONFIG, P4PORT, tickets, ...) away from the test server.
    // Windows registry values set with 'p4 set' still apply, but every one that matters is overridden here.
    private static Dictionary<string, string?> BuildEnvironment(string rootDirectory)
    {
        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in System.Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            if (key.StartsWith("P4", StringComparison.OrdinalIgnoreCase))
            {
                environment[key] = null;
            }
        }

        environment["P4TICKETS"] = Path.Combine(rootDirectory, "tickets");
        environment["P4TRUST"] = Path.Combine(rootDirectory, "trust");
        environment["P4ENVIRO"] = Path.Combine(rootDirectory, "enviro");
        environment["P4CONFIG"] = "workspace-test-no-config";
        environment["P4IGNORE"] = "workspace-test-no-ignore";
        environment["P4CHARSET"] = "none";
        return environment;
    }

    private void IsolateEnvironment(IDictionary<string, string?> environment)
    {
        foreach (var (key, value) in P4Environment)
        {
            if (value is null)
            {
                environment.Remove(key);
            }
            else
            {
                environment[key] = value;
            }
        }
    }

    private async Task CreateSslCertificateAsync(string p4dPath, IDictionary<string, string?> p4dEnvironment, CancellationToken ct)
    {
        // p4d refuses an SSL directory other users can read.
        var sslDirectory = Path.Combine(RootDirectory, "ssl");
        Directory.CreateDirectory(sslDirectory);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(sslDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        p4dEnvironment["P4SSLDIR"] = sslDirectory;
        var generate = new ProcessStartInfo(p4dPath, ["-Gc"]) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var (key, value) in p4dEnvironment)
        {
            generate.Environment[key] = value;
        }

        using var process = Process.Start(generate) ?? throw new InvalidOperationException("Could not start p4d -Gc");
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"p4d -Gc failed with exit code {process.ExitCode}");
        }
    }

    // Synced files are read-only, and Windows refuses to delete those or files a dying process still holds.
    private static async Task DeleteDirectoryAsync(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 20)
            {
                await Task.Delay(250);
            }
        }
    }
}
