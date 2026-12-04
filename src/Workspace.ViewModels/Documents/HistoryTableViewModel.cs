using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.ViewModels.Collections;
using Workspace.ViewModels.Menus;

namespace Workspace.ViewModels.Documents;

/// <summary>One folder-history or file-history row. <see cref="Rev"/> is null in a folder history.</summary>
public sealed record HistoryRow(
    int Change,
    int? Rev,
    DateTimeOffset Time,
    string User,
    string Action,
    string Description,
    string? Type = null,
    string? Digest = null,
    long? FileSize = null)
{
    public string ChangeText => Change.ToString(CultureInfo.InvariantCulture);

    public string RevText => Rev?.ToString(CultureInfo.InvariantCulture) ?? "";

    public string DateText => Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

    public string UserText => User;

    public string ActionText => Action;

    public string DescriptionText => Description.Split('\n')[0].Trim();
}

/// <summary>
/// Paged history shared by the folder and file documents. Pages are appended without
/// duplicates, and a full page keeps the "load more" path open until the server returns a short page.
/// </summary>
public sealed partial class HistoryTableViewModel : ViewModelBase
{
    public const int DefaultPageSize = 50;

    private readonly Func<int?, CancellationToken, Task<IReadOnlyList<HistoryRow>>> _loadPage;
    private readonly Func<HistoryRow, int?> _cursorOf;
    private readonly int _pageSize;
    private readonly Action<Exception>? _reportError;
    private readonly HashSet<(int Change, int? Rev)> _seen = [];
    private CancellationToken _lifetime;
    private int? _before;
    private int _generation;
    private bool _disposed;

    public HistoryTableViewModel(
        Func<int?, CancellationToken, Task<IReadOnlyList<HistoryRow>>> loadPage,
        Func<HistoryRow, int?> cursorOf,
        int pageSize = DefaultPageSize,
        Action<Exception>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(loadPage);
        ArgumentNullException.ThrowIfNull(cursorOf);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        _loadPage = loadPage;
        _cursorOf = cursorOf;
        _pageSize = pageSize;
        _reportError = reportError;
        Rows.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmpty));
        };
    }

    public RangeObservableCollection<HistoryRow> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public bool ShowEmpty => !IsLoading && !HasError && Rows.Count == 0;

    [ObservableProperty]
    public partial bool CanLoadMore { get; private set; }

    /// <summary>Right-click menu for a row; null when the owner does not offer one.</summary>
    public Func<HistoryRow, IReadOnlyList<MenuItemViewModel>>? ContextMenuBuilder { get; set; }

    public event EventHandler<HistoryRow>? RowActivated;

    /// <summary>First page (or a refresh). Any in-flight load more is discarded.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        var generation = ++_generation;
        _lifetime = ct;
        IsLoading = true;
        IsLoadingMore = false;
        ErrorMessage = null;
        CanLoadMore = false;
        _seen.Clear();
        _before = null;

        try
        {
            var page = await _loadPage(null, ct);
            if (generation != _generation || _disposed)
            {
                return;
            }

            Rows.ReplaceAll(page);
            AddSeen(page);
            _before = page.Count > 0 ? _cursorOf(page[^1]) : null;
            CanLoadMore = page.Count == _pageSize;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (generation == _generation && !_disposed)
            {
                ErrorMessage = e.Message;
                _reportError?.Invoke(e);
            }
        }
        finally
        {
            if (generation == _generation)
            {
                IsLoading = false;
            }
        }
    }

    [RelayCommand]
    private Task LoadMoreAsync() => LoadMoreCoreAsync(_lifetime);

    [RelayCommand]
    private Task RetryAsync() => LoadAsync(_lifetime);

    /// <summary>Next page, unique rows only. The scroll code and the button both call this through the command.</summary>
    public async Task LoadMoreCoreAsync(CancellationToken ct)
    {
        if (_disposed || IsLoading || IsLoadingMore || !CanLoadMore || _before is not { } before)
        {
            return;
        }

        var generation = _generation;
        IsLoadingMore = true;
        ErrorMessage = null;
        try
        {
            var page = await _loadPage(before, ct);
            if (generation != _generation || _disposed)
            {
                return;
            }

            var added = page.Where(row => _seen.Add((row.Change, row.Rev))).ToList();
            if (added.Count > 0)
            {
                Rows.AddRange(added);
            }

            _before = page.Count > 0 ? _cursorOf(page[^1]) : null;
            // A short page is the end; a full page with no new rows would otherwise be fetched forever.
            CanLoadMore = page.Count == _pageSize && added.Count > 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (generation == _generation && !_disposed)
            {
                ErrorMessage = e.Message;
                _reportError?.Invoke(e);
            }
        }
        finally
        {
            if (generation == _generation)
            {
                IsLoadingMore = false;
            }
        }
    }

    public void Activate(HistoryRow row) => RowActivated?.Invoke(this, row);

    public void Dispose()
    {
        _disposed = true;
        _generation++;
    }

    private void AddSeen(IReadOnlyList<HistoryRow> rows)
    {
        foreach (var row in rows)
        {
            _seen.Add((row.Change, row.Rev));
        }
    }
}
