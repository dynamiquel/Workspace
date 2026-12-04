using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.TopBar;

/// <summary>
/// One row of a <see cref="PickerViewModel"/>: a title, a muted detail line and the model behind it. Items with
/// <see cref="Children"/> form a tree; the picker shows only expanded branches.
/// </summary>
public sealed partial class PickerItemViewModel : ObservableObject
{
    private readonly List<PickerItemViewModel> _children = [];

    public PickerItemViewModel(string title, string? detail, object value, bool isCurrent)
    {
        Title = title;
        Detail = detail;
        Value = value;
        IsCurrent = isCurrent;
    }

    public string Title { get; }

    public string? Detail { get; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public object Value { get; }

    public bool IsCurrent { get; }

    /// <summary>Shown only while the picker's option is checked (e.g. a workspace on another machine).</summary>
    public bool IsOptional { get; init; }

    public IReadOnlyList<PickerItemViewModel> Children => _children;

    public bool HasChildren => _children.Count > 0;

    /// <summary>Set by the picker while it flattens the tree.</summary>
    public int Depth { get; internal set; }

    /// <summary>Left indent in pixels for this row.</summary>
    public double Indent => Depth * 16;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>Every whitespace-separated term must appear in the title or detail (case-insensitive).</summary>
    public bool Matches(IReadOnlyList<string> terms) =>
        terms.All(term => Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                          || (Detail?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));

    public void AddChild(PickerItemViewModel child) => _children.Add(child);

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}
