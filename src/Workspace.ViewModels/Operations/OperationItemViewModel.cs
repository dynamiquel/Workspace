using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Operations;

namespace Workspace.ViewModels.Operations;

/// <summary>One row of the operations popup. <see cref="Refresh"/> re-reads the handle; UI-thread only.</summary>
public sealed partial class OperationItemViewModel : ViewModelBase
{
    private readonly TimeProvider _time;
    private long? _runningSince;

    public OperationItemViewModel(IOperationHandle handle, TimeProvider time)
    {
        Handle = handle;
        _time = time;
        Refresh();
    }

    public IOperationHandle Handle { get; }

    public string Title => Handle.Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFailed))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial OperationState State { get; private set; }

    /// <summary>0..100 for the progress bar.</summary>
    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>Time spent running, e.g. <c>1:05</c>; empty while queued. Updated by the panel's one-second tick.</summary>
    [ObservableProperty]
    public partial string ElapsedText { get; private set; } = "";

    /// <summary>Queued or running.</summary>
    public bool IsActive => State is OperationState.Queued or OperationState.Running;

    public bool IsFailed => State == OperationState.Failed;

    public void Refresh()
    {
        var state = Handle.State;
        var progress = Handle.LastProgress;
        State = state;
        if (state == OperationState.Running && _runningSince is null)
        {
            _runningSince = _time.GetTimestamp();
        }

        ElapsedText = _runningSince is { } started && state is OperationState.Running or OperationState.Succeeded
            ? FormatElapsed(_time.GetElapsedTime(started))
            : "";
        IsIndeterminate = state == OperationState.Running && progress?.Fraction is null;
        Percent = state switch
        {
            OperationState.Succeeded => 100,
            OperationState.Running when progress?.Fraction is { } fraction => Math.Clamp(fraction, 0, 1) * 100,
            _ => 0,
        };
        StatusText = state switch
        {
            OperationState.Queued => "Waiting",
            OperationState.Running => progress?.Detail ?? "Running",
            OperationState.Succeeded => "Done",
            OperationState.Failed => Handle.Error is { } error ? $"Failed: {error.Message}" : "Failed",
            _ => "Cancelled",
        };
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Cancel() => Handle.Cancel();

    private static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalHours >= 1
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{elapsed.Minutes}:{elapsed.Seconds:00}");
}
