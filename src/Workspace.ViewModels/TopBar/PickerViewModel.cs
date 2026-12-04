using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.TopBar;

/// <summary>
/// A dropdown with a text filter (workspace and stream pickers). The owner fills it when it opens
/// (cache first, then fresh) and acts on the picked row. Items with children form a collapsible tree.
/// UI-thread only.
/// </summary>
public sealed partial class PickerViewModel(
    string filterPlaceholder,
    Func<PickerViewModel, CancellationToken, Task> load,
    Func<PickerItemViewModel, Task> pick) : ViewModelBase
{
    private readonly HashSet<PickerItemViewModel> _observed = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<PickerItemViewModel> _all = [];
    private CancellationTokenSource? _loadCts;
    private bool _suppressLayout;

    public string FilterPlaceholder { get; } = filterPlaceholder;

    /// <summary>Checkbox text under the filter; checking it shows the <see cref="PickerItemViewModel.IsOptional"/>
    /// rows. Null hides the checkbox.</summary>
    public string? OptionText { get; init; }

    public bool HasOption => OptionText is not null;

    [ObservableProperty]
    public partial bool IsOptionChecked { get; set; }

    /// <summary>Button text: the current workspace or stream.</summary>
    [ObservableProperty]
    public partial string Label { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    /// <summary>Button tooltip; explains why the picker is disabled.</summary>
    [ObservableProperty]
    public partial string? ToolTip { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    /// <summary>The flattened rows currently visible, replaced as a whole (one change per keystroke/toggle).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial IReadOnlyList<PickerItemViewModel> Visible { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowEmpty))]
    public partial string? Error { get; set; }

    public bool HasError => Error is not null;

    public bool ShowEmpty => !IsLoading && Error is null && Visible.Count == 0;

    public string EmptyText => _all.Count == 0 ? "Nothing to show."
        : !IsOptionChecked && AllOptional(_all) ? $"Nothing to show; check \"{OptionText}\" to see more."
        : "No matches.";

    /// <summary>The view closes the popup.</summary>
    public event EventHandler? CloseRequested;

    public void SetItems(IReadOnlyList<PickerItemViewModel> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _suppressLayout = true;
        foreach (var item in _observed)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
        }

        _observed.Clear();
        _all = items;
        Observe(items);
        ExpandPathToCurrent(items);
        _suppressLayout = false;
        ApplyFilter();
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>The popup opened: clear the filter and (re)load.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        Filter = "";
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = _loadCts = new CancellationTokenSource();
        Error = null;
        IsLoading = true;
        try
        {
            await load(this, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            if (cts == _loadCts)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Picks <paramref name="item"/>, or the first visible row (Enter in the filter box).</summary>
    [RelayCommand]
    public async Task PickAsync(PickerItemViewModel? item)
    {
        item ??= Visible.Count > 0 ? Visible[0] : null;
        if (item is null)
        {
            return;
        }

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await pick(item);
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    partial void OnIsOptionCheckedChanged(bool value)
    {
        ApplyFilter();
        OnPropertyChanged(nameof(EmptyText));
    }

    private void ApplyFilter()
    {
        var terms = Filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var showOptional = IsOptionChecked;
        var result = new List<PickerItemViewModel>();
        _suppressLayout = true;
        try
        {
            if (terms.Length == 0)
            {
                foreach (var item in _all)
                {
                    AppendVisible(item, depth: 0, showOptional, result);
                }
            }
            else
            {
                foreach (var item in _all)
                {
                    FilterNode(item, depth: 0, terms, showOptional, result);
                }
            }
        }
        finally
        {
            _suppressLayout = false;
        }

        Visible = result;
    }

    private static void AppendVisible(
        PickerItemViewModel item, int depth, bool showOptional, List<PickerItemViewModel> result)
    {
        if (!showOptional && item.IsOptional)
        {
            return;
        }

        item.Depth = depth;
        result.Add(item);
        if (!item.IsExpanded)
        {
            return;
        }

        foreach (var child in item.Children)
        {
            AppendVisible(child, depth + 1, showOptional, result);
        }
    }

    private static bool FilterNode(
        PickerItemViewModel item, int depth, IReadOnlyList<string> terms, bool showOptional,
        List<PickerItemViewModel> result)
    {
        if (!showOptional && item.IsOptional)
        {
            return false;
        }

        if (item.Matches(terms))
        {
            item.IsExpanded = true;
            AppendAll(item, depth, showOptional, result);
            return true;
        }

        var children = new List<PickerItemViewModel>();
        foreach (var child in item.Children)
        {
            FilterNode(child, depth + 1, terms, showOptional, children);
        }

        if (children.Count == 0)
        {
            return false;
        }

        item.IsExpanded = true;
        item.Depth = depth;
        result.Add(item);
        result.AddRange(children);
        return true;
    }

    private static void AppendAll(
        PickerItemViewModel item, int depth, bool showOptional, List<PickerItemViewModel> result)
    {
        if (!showOptional && item.IsOptional)
        {
            return;
        }

        item.Depth = depth;
        result.Add(item);
        foreach (var child in item.Children)
        {
            AppendAll(child, depth + 1, showOptional, result);
        }
    }

    private static bool ExpandPathToCurrent(IEnumerable<PickerItemViewModel> items)
    {
        foreach (var item in items)
        {
            if (item.IsCurrent)
            {
                return true;
            }

            if (ExpandPathToCurrent(item.Children))
            {
                item.IsExpanded = true;
                return true;
            }
        }

        return false;
    }

    private static bool AllOptional(IEnumerable<PickerItemViewModel> items) =>
        items.All(item => item.IsOptional && AllOptional(item.Children));

    private void Observe(IEnumerable<PickerItemViewModel> items)
    {
        foreach (var item in items)
        {
            if (_observed.Add(item))
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }

            Observe(item.Children);
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_suppressLayout && e.PropertyName == nameof(PickerItemViewModel.IsExpanded))
        {
            ApplyFilter();
        }
    }
}
