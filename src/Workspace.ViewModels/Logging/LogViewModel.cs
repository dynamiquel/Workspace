using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Logging;
using Workspace.ViewModels.Collections;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Logging;

/// <summary>
/// The log panel: every p4 command and tool line from <see cref="P4CommandLogSink"/>. Sink changes are
/// batched into at most one UI update per <see cref="FlushInterval"/>, so a burst of commands cannot flood the UI.
/// </summary>
public sealed partial class LogViewModel : ViewModelBase, IDisposable
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(100);

    private readonly P4CommandLogSink _sink;
    private readonly IUiDispatcher _dispatcher;
    private readonly IPlatformService _platform;
    private readonly ITimer _timer;
    private int _flushScheduled;
    private bool _disposed;

    public LogViewModel(P4CommandLogSink sink, IUiDispatcher dispatcher, IPlatformService platform, TimeProvider time)
    {
        _sink = sink;
        _dispatcher = dispatcher;
        _platform = platform;
        _timer = time.CreateTimer(_ => dispatcher.Post(Flush), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        sink.Changed += OnSinkChanged;
        Flush();
    }

    /// <summary>Oldest first; holds at most the sink's capacity.</summary>
    public RangeObservableCollection<LogLineViewModel> Lines { get; } = [];

    public void Dispose()
    {
        _disposed = true;
        _sink.Changed -= OnSinkChanged;
        _timer.Dispose();
    }

    /// <summary>Applies the sink's current contents: drops evicted lines, updates finished ones, appends new ones.</summary>
    public void Flush()
    {
        if (_disposed)
        {
            return;
        }

        // Reset first: a change after the snapshot schedules another flush.
        Volatile.Write(ref _flushScheduled, 0);
        var snapshot = _sink.Snapshot();
        if (snapshot.Count == 0)
        {
            if (Lines.Count > 0)
            {
                Lines.Clear();
            }

            return;
        }

        var first = snapshot[0].Sequence;
        var drop = 0;
        while (drop < Lines.Count && Lines[drop].Sequence < first)
        {
            drop++;
        }

        Lines.RemoveFromStart(drop);

        // Sequences are contiguous in both lists, so a line's index in the snapshot is its offset from the first.
        foreach (var line in Lines)
        {
            var index = line.Sequence - first;
            if (index < snapshot.Count && !ReferenceEquals(line.Entry, snapshot[(int)index]))
            {
                line.Entry = snapshot[(int)index];
            }
        }

        var next = Lines.Count == 0 ? 0 : Lines[^1].Sequence - first + 1;
        if (next < snapshot.Count)
        {
            var added = new List<LogLineViewModel>(snapshot.Count - (int)next);
            for (var i = (int)next; i < snapshot.Count; i++)
            {
                added.Add(new LogLineViewModel(snapshot[i]));
            }

            Lines.AddRange(added);
        }
    }

    [RelayCommand]
    private Task CopyAllAsync() => _platform.CopyTextAsync(string.Join(Environment.NewLine, Lines.Select(l => l.CopyText)));

    [RelayCommand]
    private void Clear()
    {
        _sink.Clear();
        Lines.Clear();
    }

    private void OnSinkChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _flushScheduled, 1) == 0)
        {
            _timer.Change(FlushInterval, Timeout.InfiniteTimeSpan);
        }
    }
}
