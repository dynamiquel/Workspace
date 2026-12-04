using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Workspace.Core.Operations;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Operations;

/// <summary>
/// The status bar operations indicator and popup: <see cref="IOperationQueue.Active"/> mirrored
/// onto the UI thread. Finished operations linger for as long as the queue keeps them (3 s).
/// </summary>
public sealed partial class OperationsViewModel : ViewModelBase, IDisposable
{
    private readonly IOperationQueue _queue;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly ITimer _tick;
    private readonly Dictionary<IOperationHandle, OperationItemViewModel> _items = [];
    private bool _disposed;

    public OperationsViewModel(IOperationQueue queue, IUiDispatcher dispatcher, TimeProvider time)
    {
        _queue = queue;
        _dispatcher = dispatcher;
        _time = time;
        // One panel-wide tick keeps elapsed time moving even while p4 has not emitted a file record yet.
        _tick = time.CreateTimer(_ => _dispatcher.Post(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        queue.ActiveChanged += OnActiveChanged;
        Sync();
    }

    /// <summary>Oldest first, like the queue.</summary>
    public ObservableCollection<OperationItemViewModel> Items { get; } = [];

    /// <summary>Queued plus running operations.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(Summary))]
    public partial int ActiveCount { get; private set; }

    public bool IsBusy => ActiveCount > 0;

    public bool HasItems => Items.Count > 0;

    public string Summary => ActiveCount switch
    {
        0 => "No operations running",
        1 => "1 operation running",
        _ => $"{ActiveCount} operations running",
    };

    /// <summary>
    /// The status bar's one-line activity text: percent, current file/detail and elapsed time. It updates every
    /// second, so a long p4 sync that has not printed its first file yet still looks alive.
    /// </summary>
    [ObservableProperty]
    public partial string CurrentText { get; private set; } = "";

    public void Dispose()
    {
        _disposed = true;
        _tick.Dispose();
        _queue.ActiveChanged -= OnActiveChanged;
        foreach (var handle in _items.Keys)
        {
            handle.Changed -= OnHandleChanged;
        }

        _items.Clear();
    }

    private void OnActiveChanged(object? sender, EventArgs e) => _dispatcher.Post(Sync);

    private void OnHandleChanged(object? sender, EventArgs e)
    {
        if (sender is IOperationHandle handle)
        {
            _dispatcher.Post(() => RefreshItem(handle));
        }
    }

    private void Sync()
    {
        if (_disposed)
        {
            return;
        }

        var active = _queue.Active;
        var keep = new HashSet<IOperationHandle>(active);
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            var handle = Items[i].Handle;
            if (!keep.Contains(handle))
            {
                handle.Changed -= OnHandleChanged;
                _items.Remove(handle);
                Items.RemoveAt(i);
            }
        }

        foreach (var handle in active)
        {
            if (_items.ContainsKey(handle))
            {
                continue;
            }

            // Subscribe before the first read so no change is missed.
            handle.Changed += OnHandleChanged;
            var item = new OperationItemViewModel(handle, _time);
            _items.Add(handle, item);
            Items.Add(item);
        }

        UpdateCount();
        OnPropertyChanged(nameof(HasItems));
    }

    private void RefreshItem(IOperationHandle handle)
    {
        if (_items.TryGetValue(handle, out var item))
        {
            item.Refresh();
            UpdateCount();
        }
    }

    private void Tick()
    {
        if (_disposed || Items.Count == 0)
        {
            return;
        }

        foreach (var item in Items)
        {
            if (item.IsActive)
            {
                item.Refresh();
            }
        }

        UpdateCount();
    }

    private void UpdateCount()
    {
        ActiveCount = Items.Count(i => i.IsActive);
        CurrentText = BuildCurrentText();
    }

    private string BuildCurrentText()
    {
        var item = Items.FirstOrDefault(i => i.State == OperationState.Running)
                   ?? Items.FirstOrDefault(i => i.IsActive);
        if (item is null)
        {
            return "";
        }

        if (item.State == OperationState.Queued)
        {
            return $"Waiting: {item.Title}";
        }

        var progress = item.Handle.LastProgress;
        var percent = progress?.Fraction is { } fraction
            ? $"{Math.Clamp(fraction, 0, 1) * 100:0}% "
            : "";
        var detail = string.IsNullOrWhiteSpace(progress?.Detail) ? item.Title : progress!.Detail;
        var elapsed = item.ElapsedText.Length > 0 ? $" ({item.ElapsedText})" : "";
        return $"{percent}{detail}{elapsed}";
    }
}
