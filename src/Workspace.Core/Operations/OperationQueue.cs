using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Operations;

/// <summary>Runs operation bodies on the thread pool, limited per lane.</summary>
public sealed partial class OperationQueue(TimeProvider time, ILogger<OperationQueue> logger) : IOperationQueue
{
    private static readonly TimeSpan RemoveDelay = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _readLane = new(4, 4);
    private readonly SemaphoreSlim _writeLane = new(1, 1);
    private readonly SemaphoreSlim _backgroundLane = new(1, 1);
    private readonly Lock _activeLock = new();
    private IReadOnlyList<IOperationHandle> _active = [];
    private long _lastId;

    public event EventHandler? ActiveChanged;

    /// <summary>A snapshot. Only operations with <see cref="OperationRequest.ShowInUi"/> are listed.</summary>
    public IReadOnlyList<IOperationHandle> Active => Volatile.Read(ref _active);

    public IOperationHandle Enqueue(OperationRequest request) => Start(request, CancellationToken.None);

    public async Task<T> RunAsync<T>(string title, OperationLane lane, Func<OperationContext, Task<T>> body,
                                     CancellationToken ct = default, bool showInUi = false)
    {
        ArgumentNullException.ThrowIfNull(body);

        T result = default!;
        var handle = Start(new OperationRequest(title, lane, async context => result = await body(context).ConfigureAwait(false))
        {
            ShowInUi = showInUi,
        }, ct);
        await handle.Completion.ConfigureAwait(false);

        if (handle.State == OperationState.Succeeded)
        {
            return result;
        }

        ExceptionDispatchInfo.Throw(handle.Error ?? handle.Cancellation ?? new OperationCanceledException(ct));
        throw new UnreachableException();
    }

    private OperationHandle Start(OperationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Body);
        var lane = request.Lane switch
        {
            OperationLane.Read => _readLane,
            OperationLane.Write => _writeLane,
            OperationLane.Background => _backgroundLane,
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Lane, "Unknown lane."),
        };

        var handle = new OperationHandle(Interlocked.Increment(ref _lastId), request, time);
        if (request.ShowInUi)
        {
            UpdateActive(active => [.. active, handle]);
        }

        // Registered before the body is scheduled, so an already-cancelled token never runs it.
        var registration = ct.Register(handle.Cancel);
        _ = Task.Run(() => ExecuteAsync(handle, lane, request, registration));
        return handle;
    }

    private async Task ExecuteAsync(OperationHandle handle, SemaphoreSlim lane, OperationRequest request,
                                    CancellationTokenRegistration registration)
    {
        using var _ = registration;
        try
        {
            await lane.WaitAsync(handle.Context.CancellationToken).ConfigureAwait(false);
            try
            {
                handle.SetRunning();
                await request.Body(handle.Context).ConfigureAwait(false);
            }
            finally
            {
                lane.Release();
            }

            handle.Finish(OperationState.Succeeded, null);
        }
        catch (OperationCanceledException ex)
        {
            handle.Finish(OperationState.Cancelled, ex);
        }
        catch (Exception ex)
        {
            LogOperationFailed(logger, handle.Title, ex);
            handle.Finish(OperationState.Failed, ex);
        }

        if (request.ShowInUi)
        {
            await Task.Delay(RemoveDelay, time).ConfigureAwait(false);
            UpdateActive(active => [.. active.Where(other => other != handle)]);
        }
    }

    private void UpdateActive(Func<IReadOnlyList<IOperationHandle>, IOperationHandle[]> change)
    {
        lock (_activeLock)
        {
            Volatile.Write(ref _active, change(_active));
        }

        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {Title} failed")]
    private static partial void LogOperationFailed(ILogger logger, string title, Exception exception);
}
