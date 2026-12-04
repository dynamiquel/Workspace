using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Workspace.Core.Commands;

namespace Workspace.Core.Backend;

/// <summary>
/// The app's <see cref="IP4Runner"/>. On LoginRequired / TrustRequired it asks <see cref="ILoginPrompt"/>, logs in
/// or trusts, and retries the command once (the only automatic retry, to keep server load bounded). Concurrent failures for one
/// connection share a single prompt: a generation counter tells a waiter that someone else already logged in.
/// </summary>
public sealed partial class LoginRetryRunner(IP4Runner inner, ILoginPrompt prompt, ILogger<LoginRetryRunner> logger) : IP4Runner
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, AuthState> _states = new(StringComparer.Ordinal);

    public async Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cmd);
        if (IsAuthCommand(cmd))
        {
            return await inner.RunAsync(ctx, cmd, ct, throwOnError).ConfigureAwait(false);
        }

        var observed = Observe(ctx);
        try
        {
            return await inner.RunAsync(ctx, cmd, ct, throwOnError).ConfigureAwait(false);
        }
        catch (P4Exception e) when (IsRecoverable(e))
        {
            await RecoverAsync(ctx, e, observed, ct).ConfigureAwait(false);
        }

        // The prompt may have completed on the UI thread; p4 must never start there.
        return await Task.Run(() => inner.RunAsync(ctx, cmd, ct, throwOnError), ct).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cmd);
        var observed = Observe(ctx);
        P4Exception? failure = null;
        await using (var outputs = inner.StreamAsync(ctx, cmd, ct).GetAsyncEnumerator(ct))
        {
            var yielded = false;
            while (true)
            {
                try
                {
                    if (!await outputs.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }
                }
                // Retrying after outputs went out would deliver them twice.
                catch (P4Exception e) when (!yielded && !IsAuthCommand(cmd) && IsRecoverable(e))
                {
                    failure = e;
                    break;
                }

                yielded = true;
                yield return outputs.Current;
            }
        }

        if (failure is null)
        {
            yield break;
        }

        await RecoverAsync(ctx, failure, observed, ct).ConfigureAwait(false);
        await using var retry = inner.StreamAsync(ctx, cmd, ct).GetAsyncEnumerator(ct);
        // The first MoveNextAsync starts p4: keep it off the thread the prompt completed on.
        var hasNext = await Task.Run(() => retry.MoveNextAsync().AsTask(), ct).ConfigureAwait(false);
        while (hasNext)
        {
            yield return retry.Current;
            hasNext = await retry.MoveNextAsync().ConfigureAwait(false);
        }
    }

    private static bool IsAuthCommand(P4Command cmd) => cmd.Name is "login" or "logout" or "trust";

    private static bool IsRecoverable(P4Exception e) => e.Kind is P4ErrorKind.LoginRequired or P4ErrorKind.TrustRequired;

    private static string Key(P4Context ctx) => ctx.Port + "\n" + ctx.User;

    private Generations Observe(P4Context ctx)
    {
        lock (_lock)
        {
            return _states.TryGetValue(Key(ctx), out var state) ? new(state.Login, state.Trust) : default;
        }
    }

    private Task RecoverAsync(P4Context ctx, P4Exception error, Generations observed, CancellationToken ct)
    {
        Task pending;
        lock (_lock)
        {
            if (!_states.TryGetValue(Key(ctx), out var state))
            {
                state = new AuthState();
                _states.Add(Key(ctx), state);
            }

            if (error.Kind == P4ErrorKind.LoginRequired)
            {
                if (state.Login != observed.Login)
                {
                    return Task.CompletedTask;
                }

                pending = state.PendingLogin ??= Task.Run(() => LoginAsync(ctx, state));
            }
            else
            {
                if (state.Trust != observed.Trust)
                {
                    return Task.CompletedTask;
                }

                pending = state.PendingTrust ??= Task.Run(() => TrustAsync(ctx, error.Message, state));
            }
        }

        // Each caller may stop waiting; the prompt stays until the user answers it.
        return pending.WaitAsync(ct);
    }

    private async Task LoginAsync(P4Context ctx, AuthState state)
    {
        var succeeded = false;
        try
        {
            string? error = null;
            if (ctx.UsesSso)
            {
                try
                {
                    await LoginOnceAsync(ctx, password: null).ConfigureAwait(false);
                    succeeded = true;
                    LogLoggedIn(logger, ctx.User, ctx.Port);
                }
                catch (P4Exception e) when (e.Kind is P4ErrorKind.Generic or P4ErrorKind.LoginRequired)
                {
                    error = e.Message;
                }
            }

            while (!succeeded)
            {
                var password = await prompt.RequestPasswordAsync(ctx, error, CancellationToken.None).ConfigureAwait(false)
                    ?? throw new OperationCanceledException("Login was cancelled.");
                try
                {
                    await LoginOnceAsync(ctx, password).ConfigureAwait(false);
                    succeeded = true;
                    LogLoggedIn(logger, ctx.User, ctx.Port);
                }
                catch (P4Exception e) when (e.Kind is P4ErrorKind.Generic or P4ErrorKind.LoginRequired)
                {
                    error = e.Message;
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                state.PendingLogin = null;
                if (succeeded)
                {
                    state.Login++;
                }
            }
        }
    }

    /// <summary>
    /// Runs one login. A zero exit code means success even when stderr carried SSO text such as
    /// "Navigate to URL: ..."; only a failed exit is treated as a login error.
    /// </summary>
    private async Task LoginOnceAsync(P4Context ctx, string? password)
    {
        var command = password is null ? P4Commands.LoginSso() : P4Commands.Login(password);
        var result = await Task.Run(() => inner.RunAsync(ctx, command, CancellationToken.None, throwOnError: false))
                               .ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return;
        }

        var message = string.Join("\n", result.Errors.Select(e => e.Text));
        throw new P4Exception(P4ErrorKind.Generic,
                              string.IsNullOrWhiteSpace(message) ? "p4 login failed." : message, command);
    }

    private async Task TrustAsync(P4Context ctx, string serverMessage, AuthState state)
    {
        var succeeded = false;
        try
        {
            var fingerprint = TrustFingerprint.Find(serverMessage);
            if (!await prompt.ConfirmTrustAsync(ctx, serverMessage, fingerprint, CancellationToken.None).ConfigureAwait(false))
            {
                throw new OperationCanceledException("The server was not trusted.");
            }

            await Task.Run(() => inner.RunAsync(ctx, P4Commands.TrustAccept(), CancellationToken.None)).ConfigureAwait(false);
            succeeded = true;
            LogTrusted(logger, ctx.Port, fingerprint);
        }
        finally
        {
            lock (_lock)
            {
                state.PendingTrust = null;
                if (succeeded)
                {
                    state.Trust++;
                }
            }
        }
    }

    private readonly record struct Generations(int Login, int Trust);

    private sealed class AuthState
    {
        public int Login { get; set; }

        public int Trust { get; set; }

        public Task? PendingLogin { get; set; }

        public Task? PendingTrust { get; set; }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Logged in as {User} on {Port}")]
    private static partial void LogLoggedIn(ILogger logger, string user, string port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Trusted {Port} with fingerprint {Fingerprint}")]
    private static partial void LogTrusted(ILogger logger, string port, string? fingerprint);
}
