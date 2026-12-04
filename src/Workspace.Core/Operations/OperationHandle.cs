namespace Workspace.Core.Operations;

/// <summary>State of one queued operation. Also the body's progress sink, which coalesces reports.</summary>
internal sealed class OperationHandle : IOperationHandle, IProgress<OperationProgress>
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _progressLock = new();
    private volatile OperationState _state;
    private volatile OperationProgress? _lastProgress;
    private int _finished;
    private long? _lastRaised;
    private bool _flushPending;
    private ITimer? _flushTimer;

    public OperationHandle(long id, OperationRequest request, TimeProvider time)
    {
        Id = id;
        Title = request.Title;
        Lane = request.Lane;
        _time = time;
        Context = new OperationContext(_cancellation.Token, this);
    }

    public event EventHandler? Changed;

    public long Id { get; }
    public string Title { get; }
    public OperationLane Lane { get; }
    public OperationState State => _state;
    public OperationProgress? LastProgress => _lastProgress;
    public Exception? Error { get; private set; }
    public Task Completion => _completion.Task;

    internal OperationContext Context { get; }

    /// <summary>The exception that cancelled the operation, for <see cref="OperationQueue.RunAsync{T}"/> to rethrow.</summary>
    internal OperationCanceledException? Cancellation { get; private set; }

    private bool IsFinished => _state >= OperationState.Succeeded;

    public void Cancel()
    {
        if (!IsFinished)
        {
            _cancellation.Cancel();
        }
    }

    /// <summary>Stores the latest report; raises <see cref="Changed"/> at most once per 100 ms, always for the last one.</summary>
    public void Report(OperationProgress value)
    {
        _lastProgress = value;
        lock (_progressLock)
        {
            if (_flushPending || IsFinished)
            {
                return;
            }

            var now = _time.GetTimestamp();
            if (_lastRaised is { } last && _time.GetElapsedTime(last, now) is var since && since < ProgressInterval)
            {
                _flushPending = true;
                _flushTimer ??= _time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _flushTimer.Change(ProgressInterval - since, Timeout.InfiniteTimeSpan);
                return;
            }

            _lastRaised = now;
        }

        RaiseChanged();
    }

    internal void SetRunning()
    {
        _state = OperationState.Running;
        RaiseChanged();
    }

    /// <summary>First call wins. Completion is set even if a <see cref="Changed"/> handler throws.</summary>
    internal void Finish(OperationState state, Exception? error)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
        {
            return;
        }

        if (error is OperationCanceledException cancelled)
        {
            Cancellation = cancelled;
        }
        else
        {
            Error = error;
        }

        _state = state;
        lock (_progressLock)
        {
            _flushPending = false;
            _flushTimer?.Dispose();
            _flushTimer = null;
        }

        try
        {
            RaiseChanged();
        }
        finally
        {
            _completion.TrySetResult();
        }
    }

    private void Flush()
    {
        lock (_progressLock)
        {
            if (!_flushPending)
            {
                return;
            }

            _flushPending = false;
            _lastRaised = _time.GetTimestamp();
        }

        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
