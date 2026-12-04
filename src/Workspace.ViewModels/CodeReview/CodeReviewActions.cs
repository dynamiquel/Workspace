using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.CodeReview;

/// <summary>
/// P4 Code Review actions. The URL is loaded once per connection; the menu entries are hidden when the server
/// has no <c>P4.Swarm.URL</c>. Creating a review shelves unshelved opened files first.
/// </summary>
public sealed partial class CodeReviewActions : ViewModelBase, IDisposable
{
    private readonly SessionViewModel _session;
    private readonly ICodeReviewService _codeReview;
    private readonly IChangelistService _changelists;
    private readonly IOperationQueue _queue;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly IPlatformService _platform;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<CodeReviewActions> _logger;
    private bool _disposed;
    private int _refreshing;

    public CodeReviewActions(
        SessionViewModel session,
        ICodeReviewService codeReview,
        IChangelistService changelists,
        IOperationQueue queue,
        IDialogService dialogs,
        IToastService toasts,
        IPlatformService platform,
        IUiDispatcher dispatcher,
        ILogger<CodeReviewActions> logger)
    {
        _session = session;
        _codeReview = codeReview;
        _changelists = changelists;
        _queue = queue;
        _dialogs = dialogs;
        _toasts = toasts;
        _platform = platform;
        _dispatcher = dispatcher;
        _logger = logger;
        _session.SessionChanged += OnSessionChanged;
    }

    [ObservableProperty]
    public partial bool IsAvailable { get; private set; }

    [ObservableProperty]
    public partial string? CodeReviewUrl { get; private set; }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        if (!_session.IsReady || _session.Context is not { } ctx)
        {
            IsAvailable = false;
            CodeReviewUrl = null;
            return;
        }

        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            var url = await _queue.RunAsync("Reading the P4 Code Review URL", OperationLane.Read,
                op => _codeReview.GetCodeReviewUrlAsync(ctx, op.CancellationToken), ct);
            if (!_disposed)
            {
                CodeReviewUrl = url;
                IsAvailable = url is not null;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                IsAvailable = false;
                CodeReviewUrl = null;
                Log.LoadFailed(_logger, e);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    /// <summary>Opens the CL's review; when none exists, offers to create it.</summary>
    public async Task OpenReviewAsync(int change, CancellationToken ct = default)
    {
        if (!await EnsureUrlAsync(ct) || CodeReviewUrl is not { } url || _session.Context is not { } ctx)
        {
            return;
        }

        try
        {
            var review = await _queue.RunAsync("Finding the review in P4 Code Review", OperationLane.Read,
                op => _codeReview.FindReviewAsync(ctx, change, op.CancellationToken), ct);
            if (review is { } id)
            {
                _platform.OpenUrl(_codeReview.ReviewUrl(url, id));
                return;
            }

            if (await _dialogs.ConfirmAsync("Open review in P4 Code Review",
                    $"No review exists for change {change}. Create one?", "Create review"))
            {
                await CreateCoreAsync(change, description: null, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "open", change, e);
            await _dialogs.ShowErrorAsync("Open review in P4 Code Review", e.Message);
        }
    }

    /// <summary>Shelves unshelved opened files, creates the review and opens it in the browser.</summary>
    public async Task CreateReviewAsync(int change, string? description, CancellationToken ct = default)
    {
        if (!await EnsureUrlAsync(ct))
        {
            return;
        }

        try
        {
            await CreateCoreAsync(change, description, ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.ActionFailed(_logger, "create", change, e);
            await _dialogs.ShowErrorAsync("Create review in P4 Code Review", e.Message);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _session.SessionChanged -= OnSessionChanged;
    }

    private async Task CreateCoreAsync(int change, string? description, CancellationToken ct)
    {
        if (CodeReviewUrl is not { } url || _session.Context is not { } ctx)
        {
            return;
        }

        var files = await _queue.RunAsync("Reading the changelist", OperationLane.Read,
            op => _changelists.GetPendingFilesAsync(ctx, change, op.CancellationToken), ct);
        var shelved = files.Shelved.Select(file => file.DepotPath).ToHashSet(StringComparer.Ordinal);
        var unshelved = files.Opened
            .Where(file => !shelved.Contains(file.DepotPath))
            .Select(file => file.DepotPath)
            .ToList();
        if (unshelved.Count > 0)
        {
            await _queue.RunAsync($"Shelving change {change}", OperationLane.Write,
                async op => { await _changelists.ShelveAsync(ctx, change, null, op.CancellationToken); return true; },
                ct, showInUi: true);
            _toasts.Show($"Shelved {unshelved.Count} {(unshelved.Count == 1 ? "file" : "files")} for P4 Code Review",
                         ToastKind.Success);
        }

        var review = await _queue.RunAsync("Creating the review in P4 Code Review", OperationLane.Background,
            op => _codeReview.CreateReviewAsync(ctx, change, description, op.CancellationToken), ct, showInUi: true);
        _toasts.Show($"Created review {review} in P4 Code Review", ToastKind.Success);
        _platform.OpenUrl(_codeReview.ReviewUrl(url, review));
    }

    private async Task<bool> EnsureUrlAsync(CancellationToken ct)
    {
        if (!IsAvailable)
        {
            await RefreshAsync(ct);
        }

        return IsAvailable;
    }

    private void OnSessionChanged(object? sender, EventArgs e) =>
        _dispatcher.Post(() => _ = RefreshAsync());

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the P4 Code Review URL")]
        public static partial void LoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "P4 Code Review action {Action} for change {Change} failed")]
        public static partial void ActionFailed(ILogger logger, string action, int change, Exception exception);
    }
}
