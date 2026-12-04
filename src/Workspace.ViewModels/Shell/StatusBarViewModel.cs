using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Operations;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Shell;

/// <summary>
/// Bottom bar: operations and last-synced state. The status text is the last full-workspace sync recorded
/// by this app, falling back to the approximate have change.
/// </summary>
public sealed partial class StatusBarViewModel : ViewModelBase, IDisposable
{
    private readonly ISyncService _sync;
    private readonly IOperationQueue _queue;
    private readonly IChangeNotifier _notifier;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<StatusBarViewModel> _logger;
    private int _refreshing;
    private bool _disposed;

    public StatusBarViewModel(
        SessionViewModel session,
        OperationsViewModel operations,
        SyncActions syncActions,
        ISyncService sync,
        IOperationQueue queue,
        IChangeNotifier notifier,
        IUiDispatcher dispatcher,
        ILogger<StatusBarViewModel> logger)
    {
        Session = session;
        Operations = operations;
        SyncActions = syncActions;
        _sync = sync;
        _queue = queue;
        _notifier = notifier;
        _dispatcher = dispatcher;
        _logger = logger;
        session.SessionChanged += OnSessionChanged;
        notifier.Changed += OnChanged;
    }

    public SessionViewModel Session { get; }

    public OperationsViewModel Operations { get; }

    public SyncActions SyncActions { get; }

    [ObservableProperty]
    public partial string SyncedText { get; private set; } = "Synced: unknown";

    [RelayCommand]
    private Task GetLatestAsync() => SyncActions.GetLatestAsync();

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        if (!Session.IsReady || Session.Context is not { Client: { } client } ctx)
        {
            SyncedText = "Synced: unknown";
            return;
        }

        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            var last = await _queue.RunAsync("Reading the last sync", OperationLane.Read,
                op => _sync.GetLastFullSyncAsync(client, op.CancellationToken), ct);
            if (_disposed)
            {
                return;
            }

            if (last is not null)
            {
                var local = last.SyncedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
                SyncedText = $"Synced @{last.Change} {local}";
                return;
            }

            var approx = await _queue.RunAsync("Reading the have change", OperationLane.Read,
                op => _sync.GetApproxHaveChangeAsync(ctx, op.CancellationToken), ct);
            if (!_disposed)
            {
                SyncedText = approx is > 0 ? $"Synced: unknown (approx @{approx})" : "Synced: unknown";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                SyncedText = "Synced: unknown";
                Log.LoadFailed(_logger, e);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Session.SessionChanged -= OnSessionChanged;
        _notifier.Changed -= OnChanged;
    }

    private void OnSessionChanged(object? sender, EventArgs e) => _dispatcher.Post(() => _ = RefreshAsync());

    private void OnChanged(object? sender, ChangeScope scope)
    {
        if (scope is ChangeScope.Have)
        {
            _dispatcher.Post(() => _ = RefreshAsync());
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the last sync failed")]
        public static partial void LoadFailed(ILogger logger, Exception exception);
    }
}
