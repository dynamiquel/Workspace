using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;

namespace Workspace.Core.Tests.Backend;

public sealed class LoginRetryRunnerTests
{
    private const string Fingerprint = "AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99:AA:BB:CC:DD";

    private static readonly P4Context Ctx = new("ssl:perforce:1666", "bob", "bob-dev", null);
    private static readonly P4Command Changes = new("changes", ["-m1"]);

    [Fact]
    public async Task RunAsync_LoginRequired_LogsInAndRetriesOnce()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("secret");

        var result = await CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct);

        Assert.Single(result.Records);
        Assert.Equal(1, prompt.PasswordRequests);
        Assert.Equal(["changes", "login", "changes"], inner.Calls);
        Assert.Equal("secret\n", inner.LastLoginStdin);
    }

    [Fact]
    public async Task RunAsync_StillLoginRequiredAfterLogin_DoesNotRetryAgain()
    {
        var inner = new FakeRunner { LoggedIn = false, IgnoreLogin = true };
        var prompt = new FakePrompt("secret");

        var error = await Assert.ThrowsAsync<P4Exception>(() => CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct));

        Assert.Equal(P4ErrorKind.LoginRequired, error.Kind);
        Assert.Equal(1, prompt.PasswordRequests);
        Assert.Equal(["changes", "login", "changes"], inner.Calls);
    }

    [Fact]
    public async Task RunAsync_ConcurrentFailures_ShareOnePrompt()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompt = new FakePrompt(_ => answer.Task);
        var runner = CreateRunner(inner, prompt);

        var runs = Enumerable.Range(0, 5).Select(_ => Task.Run(() => runner.RunAsync(Ctx, Changes, Ct))).ToList();
        await WaitUntilAsync(() => inner.Failures == 5);
        answer.SetResult("secret");
        await Task.WhenAll(runs);

        Assert.Equal(1, prompt.PasswordRequests);
        Assert.Equal(1, inner.Calls.Count(c => c == "login"));
        Assert.Equal(10, inner.Calls.Count(c => c == "changes"));
    }

    [Fact]
    public async Task RunAsync_LaterFailureAfterSharedLogin_PromptsAgain()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("secret");
        var runner = CreateRunner(inner, prompt);
        await runner.RunAsync(Ctx, Changes, Ct);

        inner.LoggedIn = false;
        await runner.RunAsync(Ctx, Changes, Ct);

        Assert.Equal(2, prompt.PasswordRequests);
    }

    [Fact]
    public async Task RunAsync_CancelAtPrompt_ThrowsOperationCanceled()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt((string?)null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct));

        Assert.Equal(["changes"], inner.Calls);
    }

    [Fact]
    public async Task RunAsync_CallerCancelsWhileWaiting_ThrowsAndPromptStaysOpen()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompt = new FakePrompt(_ => answer.Task);
        using var cancel = new CancellationTokenSource();

        var run = CreateRunner(inner, prompt).RunAsync(Ctx, Changes, cancel.Token);
        await WaitUntilAsync(() => prompt.PasswordRequests == 1);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        answer.SetResult(null);
    }

    [Fact]
    public async Task RunAsync_WrongPassword_PromptsAgainWithServerError()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("wrong", "secret");

        await CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct);

        Assert.Equal([null, "Password invalid."], prompt.Errors);
        Assert.Equal(["changes", "login", "login", "changes"], inner.Calls);
    }

    [Fact]
    public async Task RunAsync_SsoLogin_SkipsThePasswordPrompt()
    {
        // p4 login with P4LOGINSSO can write "Navigate to URL: ..." to stderr and still exit 0.
        var inner = new FakeRunner { LoggedIn = false, SsoLoginSucceeds = true };
        var prompt = new FakePrompt("secret");

        var result = await CreateRunner(inner, prompt).RunAsync(Ctx with { UsesSso = true }, Changes, Ct);

        Assert.Single(result.Records);
        Assert.Equal(0, prompt.PasswordRequests);
        Assert.Equal(["changes", "login", "changes"], inner.Calls);
        Assert.Null(inner.LastLoginStdin);
    }

    [Fact]
    public async Task RunAsync_SsoLoginFailure_FallsBackToThePasswordPrompt()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("secret");

        await CreateRunner(inner, prompt).RunAsync(Ctx with { UsesSso = true }, Changes, Ct);

        Assert.Equal(1, prompt.PasswordRequests);
        Assert.Equal(["changes", "login", "login", "changes"], inner.Calls);
        Assert.Equal("secret\n", inner.LastLoginStdin);
    }

    [Fact]
    public async Task RunAsync_TrustRequired_ConfirmsFingerprintTrustsAndRetries()
    {
        var inner = new FakeRunner { Trusted = false };
        var prompt = new FakePrompt("unused") { TrustAnswer = true };

        await CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct);

        Assert.Equal(Fingerprint, prompt.TrustFingerprint);
        Assert.Contains("not known", prompt.TrustMessage);
        Assert.Equal(["changes", "trust -y -f", "changes"], inner.Calls);
    }

    [Fact]
    public async Task RunAsync_TrustDeclined_ThrowsOperationCanceled()
    {
        var inner = new FakeRunner { Trusted = false };
        var prompt = new FakePrompt("unused") { TrustAnswer = false };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateRunner(inner, prompt).RunAsync(Ctx, Changes, Ct));

        Assert.Equal(["changes"], inner.Calls);
    }

    [Fact]
    public async Task RunAsync_AuthCommand_PassesThroughWithoutPrompt()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("secret");

        await Assert.ThrowsAsync<P4Exception>(() => CreateRunner(inner, prompt).RunAsync(Ctx, new P4Command("login", ["-s"]), Ct));

        Assert.Equal(0, prompt.PasswordRequests);
    }

    [Fact]
    public async Task StreamAsync_LoginRequiredBeforeOutput_Retries()
    {
        var inner = new FakeRunner { LoggedIn = false };
        var prompt = new FakePrompt("secret");
        var outputs = new List<P4Output>();

        await foreach (var output in CreateRunner(inner, prompt).StreamAsync(Ctx, Changes, Ct))
        {
            outputs.Add(output);
        }

        Assert.Single(outputs);
        Assert.Equal(["changes", "login", "changes"], inner.Calls);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LoginRetryRunner CreateRunner(FakeRunner inner, FakePrompt prompt) =>
        new(inner, prompt, NullLogger<LoginRetryRunner>.Instance);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>A server that needs a login (password "secret") and/or trust before it answers.</summary>
    private sealed class FakeRunner : IP4Runner
    {
        private readonly Lock _lock = new();
        private readonly List<string> _calls = [];
        private int _failures;

        public bool LoggedIn { get; set; } = true;

        public bool Trusted { get; set; } = true;

        /// <summary>Login reports success but the session stays logged out.</summary>
        public bool IgnoreLogin { get; init; }

        /// <summary>A passwordless login succeeds, as P4LOGINSSO does after the browser completes.</summary>
        public bool SsoLoginSucceeds { get; init; }

        public string? LastLoginStdin { get; private set; }

        public int Failures => Volatile.Read(ref _failures);

        public IReadOnlyList<string> Calls
        {
            get
            {
                lock (_lock)
                {
                    return [.. _calls];
                }
            }
        }

        public Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true) =>
            Task.FromResult(Run(cmd));

        public async IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            foreach (var record in Run(cmd).Records)
            {
                yield return new P4RecordOutput(record);
            }
        }

        private P4Result Run(P4Command cmd)
        {
            lock (_lock)
            {
                _calls.Add(cmd.Name == "trust" ? "trust " + string.Join(' ', cmd.Args) : cmd.Name);
            }

            switch (cmd.Name)
            {
                case "login" when cmd.Args.Count == 0:
                    LastLoginStdin = cmd.StdinText;
                    if (cmd.StdinText is null && SsoLoginSucceeds)
                    {
                        LoggedIn = true;
                        return new P4Result([], [new P4Message(P4Severity.Failed, "Navigate to URL: https://idp.example/login", null)], 0, "");
                    }

                    if (cmd.StdinText != "secret\n")
                    {
                        throw new P4Exception(P4ErrorKind.Generic, "Password invalid.", cmd);
                    }

                    LoggedIn = !IgnoreLogin;
                    return Empty();
                case "login":
                    return LoggedIn ? Empty() : throw new P4Exception(P4ErrorKind.LoginRequired, "Your session has expired.", cmd);
                case "trust":
                    Trusted = true;
                    return Empty();
            }

            if (!Trusted)
            {
                Interlocked.Increment(ref _failures);
                throw new P4Exception(P4ErrorKind.TrustRequired,
                    $"The authenticity of 'perforce:1666' can't be established,\nthis may be your first attempt to connect to this P4PORT.\nThe fingerprint for the key sent to your client is\n{Fingerprint}\nThe fingerprint of the server is not known.", cmd);
            }

            if (!LoggedIn)
            {
                Interlocked.Increment(ref _failures);
                throw new P4Exception(P4ErrorKind.LoginRequired, "Perforce password (P4PASSWD) invalid or unset.", cmd);
            }

            return new P4Result([new P4Record(new Dictionary<string, string> { ["change"] = "1" })], [], 0, "");
        }

        private static P4Result Empty() => new([], [], 0, "");
    }

    private sealed class FakePrompt : ILoginPrompt
    {
        private readonly Func<string?, Task<string?>> _password;
        private readonly Lock _lock = new();
        private readonly List<string?> _errors = [];
        private int _passwordRequests;

        public FakePrompt(params string?[] answers)
        {
            var queue = new Queue<string?>(answers);
            _password = _ => Task.FromResult(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
        }

        public FakePrompt(Func<string?, Task<string?>> password) => _password = password;

        public bool TrustAnswer { get; init; }

        public int PasswordRequests => Volatile.Read(ref _passwordRequests);

        public IReadOnlyList<string?> Errors
        {
            get
            {
                lock (_lock)
                {
                    return [.. _errors];
                }
            }
        }

        public string? TrustMessage { get; private set; }

        public string? TrustFingerprint { get; private set; }

        public Task<string?> RequestPasswordAsync(P4Context ctx, string? error, CancellationToken ct)
        {
            Interlocked.Increment(ref _passwordRequests);
            lock (_lock)
            {
                _errors.Add(error);
            }

            return _password(error);
        }

        public Task<bool> ConfirmTrustAsync(P4Context ctx, string serverMessage, string? fingerprint, CancellationToken ct)
        {
            TrustMessage = serverMessage;
            TrustFingerprint = fingerprint;
            return Task.FromResult(TrustAnswer);
        }
    }
}
