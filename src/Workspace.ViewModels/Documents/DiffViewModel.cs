using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Workspace.Core.Diff;
using Workspace.Core.Settings;
using Workspace.Core.Text;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// Side-by-side diff state. The owner loads the two revisions. When the right side is the writable working
/// file it is an editable buffer: edits and reverted blocks recompute the diff, and <see cref="SaveRequested"/> asks
/// the owner to write it.
/// </summary>
public sealed partial class DiffViewModel : ViewModelBase
{
    private const int EditRecomputeDelayMs = 250;
    private readonly IDiffService _diff;
    private readonly IOptionsMonitor<P4Options> _options;
    private DecodedText? _rightBaseline;
    private string _baselineText = "";
    private string _savedRightText = "";
    private string? _computedText;
    private int _generation;

    public DiffViewModel(IDiffService diff, IOptionsMonitor<P4Options> options)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(options);
        _diff = diff;
        _options = options;
    }

    [ObservableProperty]
    public partial string LeftTitle { get; private set; } = "Left";

    [ObservableProperty]
    public partial string RightTitle { get; private set; } = "Right";

    [ObservableProperty]
    public partial string LanguageId { get; private set; } = "plaintext";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Model), nameof(HasDiff), nameof(HunkCount), nameof(CurrentHunk),
                               nameof(CurrentHunkRows), nameof(CanRevertHunk), nameof(HunkText), nameof(StatsText))]
    [NotifyCanExecuteChangedFor(nameof(RevertHunkCommand), nameof(NextHunkCommand), nameof(PreviousHunkCommand))]
    public partial DiffPresentation? Presentation { get; private set; }

    public DiffModel? Model => Presentation?.Model;

    public bool HasDiff => Model is { Hunks.Count: > 0 };

    public int HunkCount => Model?.Hunks.Count ?? 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentHunk), nameof(CurrentHunkRows), nameof(CanRevertHunk), nameof(HunkText))]
    [NotifyCanExecuteChangedFor(nameof(RevertHunkCommand))]
    public partial int? CurrentHunkIndex { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRevertHunk), nameof(IsDirty), nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(RevertHunkCommand), nameof(SaveCommand))]
    public partial bool IsRightWritable { get; private set; }

    /// <summary>Ignore leading and trailing whitespace (VS Code's "ignore trim whitespace").</summary>
    [ObservableProperty]
    public partial bool IgnoreWhitespace { get; set; }

    /// <summary>Bumped whenever new content is loaded (as opposed to edited), before the texts change.</summary>
    [ObservableProperty]
    public partial int LoadVersion { get; private set; }

    [ObservableProperty]
    public partial string LeftText { get; private set; } = "";

    /// <summary>The right editor's text. Changes made here (load, revert block) are pushed into the editor.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(CanSave))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string RightText { get; private set; } = "";

    public bool IsDirty => IsRightWritable && !string.Equals(RightText, _savedRightText, StringComparison.Ordinal);

    public bool CanSave => IsDirty;

    public Hunk? CurrentHunk =>
        Model is { } model && CurrentHunkIndex is { } index && index >= 0 && index < model.Hunks.Count
            ? model.Hunks[index]
            : null;

    /// <summary>Aligned rows of the current hunk, or null.</summary>
    public RowSpan? CurrentHunkRows =>
        Presentation is { } presentation && CurrentHunkIndex is { } index && index >= 0 && index < presentation.HunkRows.Count
            ? presentation.HunkRows[index]
            : null;

    public bool CanRevertHunk => IsRightWritable && CurrentHunk is not null;

    public string HunkText => Model switch
    {
        null => "",
        { Hunks.Count: 0 } => "No changes",
        { } model when CurrentHunkIndex is { } index => $"{index + 1} of {model.Hunks.Count} changes",
        { } model => model.Hunks.Count == 1 ? "1 change" : $"{model.Hunks.Count} changes",
    };

    public string StatsText => Presentation is { Model.Hunks.Count: > 0 } presentation
        ? $"+{presentation.Added} -{presentation.Removed}"
        : "";

    public DecodedText? Left { get; private set; }

    /// <summary>The right side as last diffed (the edited buffer when writable).</summary>
    public DecodedText? Right { get; private set; }

    public string? CustomFontFamily => _options.CurrentValue.CodeFontFamily;

    public double FontSize => _options.CurrentValue.CodeFontSize > 0 ? _options.CurrentValue.CodeFontSize : 13;

    /// <summary>Raised when the owner should write the buffer (see <see cref="GetRightForSave"/>).</summary>
    public event EventHandler? SaveRequested;

    /// <summary>Raised when navigation should scroll the given hunk into view.</summary>
    public event EventHandler<int>? HunkRevealRequested;

    /// <summary>Decodes and diffs on the thread pool.</summary>
    public async Task LoadAsync(
        string fileName, byte[] leftBytes, byte[] rightBytes, bool rightWritable,
        string leftTitle, string rightTitle, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(leftBytes);
        ArgumentNullException.ThrowIfNull(rightBytes);

        var generation = ++_generation;
        IsLoading = true;
        ErrorMessage = null;
        var ignoreWhitespace = IgnoreWhitespace;
        try
        {
            var result = await Task.Run(() =>
            {
                var left = TextFileCodec.Decode(leftBytes);
                var right = TextFileCodec.Decode(rightBytes);
                return (Left: left, Right: right, Presentation: Compute(left, right, ignoreWhitespace));
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (generation == _generation)
            {
                Apply(fileName, leftTitle, rightTitle, result.Left, result.Right, result.Presentation, rightWritable);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Applies already-decoded text synchronously.</summary>
    public void SetDiff(
        string fileName, string leftTitle, string rightTitle, DecodedText left, DecodedText right,
        bool rightWritable)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        _generation++;
        Apply(fileName, leftTitle, rightTitle, left, right, Compute(left, right, IgnoreWhitespace), rightWritable);
    }

    /// <summary>The editor's text changed. Recomputes the diff after a short pause unless <paramref name="immediate"/>.</summary>
    public Task UpdateRightTextAsync(string text, bool immediate = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!IsRightWritable || string.Equals(text, RightText, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        RightText = text;
        return RecomputeAsync(immediate ? 0 : EditRecomputeDelayMs);
    }

    /// <summary>Replaces the hunk's right lines with the left lines in the buffer (VS Code "Revert Block").</summary>
    public async Task RevertHunkAsync(int hunkIndex)
    {
        if (!IsRightWritable || Left is not { } left || Right is not { } right || Model is not { } model
            || hunkIndex < 0 || hunkIndex >= model.Hunks.Count)
        {
            return;
        }

        if (!string.Equals(_computedText, RightText, StringComparison.Ordinal))
        {
            // The hunk belongs to an older diff; refresh it and let the user click again.
            await RecomputeAsync(0);
            return;
        }

        var reverted = HunkReverter.Revert(left, right, model.Hunks[hunkIndex]);
        RightText = TextEditMapper.ToEditorText(reverted);
        await RecomputeAsync(0);
    }

    /// <summary>The buffer as file content (unchanged lines keep their terminators) and the editor text it came from.</summary>
    public (DecodedText Decoded, string Text) GetRightForSave()
    {
        var baseline = _rightBaseline ?? throw new InvalidOperationException("Nothing is loaded.");
        var text = RightText;
        return (string.Equals(text, _baselineText, StringComparison.Ordinal) ? baseline : TextEditMapper.Apply(baseline, text), text);
    }

    /// <summary>The owner wrote <paramref name="saved"/>, which came from editor text <paramref name="text"/>.</summary>
    public void MarkSaved(DecodedText saved, string text)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(text);
        _rightBaseline = saved;
        _baselineText = text;
        _savedRightText = text;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Clicking a changed line makes its hunk current. Returns true when the line is inside a hunk.</summary>
    public bool SelectHunkAtLine(bool leftSide, int line)
    {
        if (Presentation is not { } presentation)
        {
            return false;
        }

        var hunk = (leftSide ? presentation.Left : presentation.Right).GroupAt(line);
        if (hunk < 0)
        {
            return false;
        }

        CurrentHunkIndex = hunk;
        return true;
    }

    /// <summary>Makes <paramref name="hunkIndex"/> current and scrolls to it.</summary>
    public void GoToHunk(int hunkIndex)
    {
        if (Model is { } model && hunkIndex >= 0 && hunkIndex < model.Hunks.Count)
        {
            CurrentHunkIndex = hunkIndex;
            HunkRevealRequested?.Invoke(this, hunkIndex);
        }
    }

    [RelayCommand(CanExecute = nameof(HasDiff))]
    private void NextHunk() => MoveHunk(1);

    [RelayCommand(CanExecute = nameof(HasDiff))]
    private void PreviousHunk() => MoveHunk(-1);

    [RelayCommand(CanExecute = nameof(CanRevertHunk))]
    private Task RevertHunk() => CurrentHunkIndex is { } index ? RevertHunkAsync(index) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => SaveRequested?.Invoke(this, EventArgs.Empty);

    partial void OnIgnoreWhitespaceChanged(bool value) => _ = RecomputeAsync(0);

    private void MoveHunk(int direction)
    {
        if (Model is not { Hunks.Count: > 0 } model)
        {
            CurrentHunkIndex = null;
            return;
        }

        var current = CurrentHunkIndex ?? (direction > 0 ? -1 : 0);
        GoToHunk((current + direction + model.Hunks.Count) % model.Hunks.Count);
    }

    private DiffPresentation Compute(DecodedText left, DecodedText right, bool ignoreWhitespace)
    {
        var model = _diff.Compute(left, right, ignoreWhitespace);
        return DiffPresentation.Build(model, left, right, InlineDiff.Compute(left, right, model.Hunks));
    }

    private async Task RecomputeAsync(int delayMs)
    {
        var generation = ++_generation;
        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs);
                if (generation != _generation)
                {
                    return;
                }
            }

            if (Left is not { } left || _rightBaseline is not { } baseline)
            {
                return;
            }

            var text = RightText;
            var baselineText = _baselineText;
            var ignoreWhitespace = IgnoreWhitespace;
            var result = await Task.Run(() =>
            {
                var right = string.Equals(text, baselineText, StringComparison.Ordinal)
                    ? baseline
                    : TextEditMapper.Apply(baseline, text);
                return (Right: right, Presentation: Compute(left, right, ignoreWhitespace));
            });
            if (generation != _generation)
            {
                return;
            }

            Right = result.Right;
            _computedText = text;
            var previous = CurrentHunkIndex;
            Presentation = result.Presentation;
            var count = result.Presentation.Model.Hunks.Count;
            CurrentHunkIndex = count == 0 ? null : Math.Clamp(previous ?? 0, 0, count - 1);
            ErrorMessage = null;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }

    private void Apply(
        string fileName, string leftTitle, string rightTitle, DecodedText left, DecodedText right,
        DiffPresentation presentation, bool rightWritable)
    {
        var rightText = TextEditMapper.ToEditorText(right);
        LoadVersion++;
        Left = left;
        Right = right;
        _rightBaseline = right;
        _baselineText = rightText;
        _savedRightText = rightText;
        _computedText = rightText;
        LeftTitle = leftTitle;
        RightTitle = rightTitle;
        LanguageId = CodeViewModel.GetLanguageId(fileName);
        IsRightWritable = rightWritable;
        LeftText = TextEditMapper.ToEditorText(left);
        RightText = rightText;
        Presentation = presentation;
        ErrorMessage = null;
        CurrentHunkIndex = presentation.Model.Hunks.Count > 0 ? 0 : null;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }
}
