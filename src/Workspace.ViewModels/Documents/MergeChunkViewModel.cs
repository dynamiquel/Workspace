using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Diff;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// One change in a three-way merge: which side(s) the result takes, VS Code merge editor style. Toggling incoming and
/// current on a conflict combines them in the order they were checked.
/// </summary>
public sealed partial class MergeChunkViewModel : ViewModelBase
{
    private readonly MergeDocumentViewModel _owner;

    internal MergeChunkViewModel(MergeDocumentViewModel owner, int chunkIndex, int conflictIndex, MergeChunk chunk)
    {
        _owner = owner;
        ChunkIndex = chunkIndex;
        Index = conflictIndex;
        Chunk = chunk;
        ApplyDefault();
    }

    /// <summary>Position in the merge's chunk list.</summary>
    public int ChunkIndex { get; }

    /// <summary>Zero-based conflict number, or -1 when this change merged cleanly.</summary>
    public int Index { get; }

    public MergeChunk Chunk { get; }

    public MergeChunkKind Kind => Chunk.Kind;

    public bool IsConflict => Chunk.Kind == MergeChunkKind.Conflict;

    public string Title => IsConflict ? $"Conflict {Index + 1}" : "Change";

    public bool HasTheirsChange => Kind is MergeChunkKind.TheirsOnly or MergeChunkKind.Both or MergeChunkKind.Conflict;

    public bool HasYoursChange => Kind is MergeChunkKind.YoursOnly or MergeChunkKind.Both or MergeChunkKind.Conflict;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Decision), nameof(IsUndecided), nameof(IsResolved), nameof(StatusText), nameof(TheirsActions), nameof(YoursActions), nameof(ResultActions), nameof(ResultTone))]
    public partial bool IncludeTheirs { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Decision), nameof(IsUndecided), nameof(IsResolved), nameof(StatusText), nameof(TheirsActions), nameof(YoursActions), nameof(ResultActions), nameof(ResultTone))]
    public partial bool IncludeYours { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(ResultActions))]
    public partial bool TheirsFirst { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Decision), nameof(IsUndecided), nameof(IsResolved), nameof(StatusText), nameof(TheirsActions), nameof(YoursActions), nameof(ResultActions), nameof(ResultTone))]
    public partial bool IsManual { get; private set; }

    public MergeDecision Decision => (IsManual, IncludeTheirs, IncludeYours) switch
    {
        (true, _, _) => MergeDecision.Manual,
        (_, true, true) => MergeDecision.Both,
        (_, true, false) => MergeDecision.Theirs,
        (_, false, true) => MergeDecision.Yours,
        _ => IsConflict ? MergeDecision.Undecided : MergeDecision.Base,
    };

    public bool IsUndecided => Decision == MergeDecision.Undecided;

    public bool IsResolved => !IsUndecided;

    public bool IsDefault => !IsManual && (IncludeTheirs, IncludeYours, TheirsFirst) == DefaultState();

    public string StatusText => Decision switch
    {
        MergeDecision.Undecided => "Unresolved conflict",
        MergeDecision.Theirs => Kind == MergeChunkKind.TheirsOnly ? "Incoming change" : "Accepted incoming",
        MergeDecision.Yours => Kind == MergeChunkKind.YoursOnly ? "Current change" : "Accepted current",
        MergeDecision.Both when Kind == MergeChunkKind.Both => "Same change on both sides",
        MergeDecision.Both => TheirsFirst ? "Accepted incoming + current" : "Accepted current + incoming",
        MergeDecision.Base => "Kept base",
        _ => "Edited manually",
    };

    public LineTone ResultTone => Decision switch
    {
        MergeDecision.Undecided => LineTone.Conflict,
        MergeDecision.Theirs => LineTone.Incoming,
        MergeDecision.Yours => LineTone.Current,
        _ => LineTone.Resolved,
    };

    /// <summary>Action bar above this change in the incoming pane.</summary>
    public IReadOnlyList<MergeHeaderAction> TheirsActions
    {
        get
        {
            if (!HasTheirsChange)
            {
                return [];
            }

            var actions = new List<MergeHeaderAction> { new("Incoming", ToggleTheirsCommand, IncludeTheirs && !IsManual, LineTone.Incoming) };
            if (IsConflict)
            {
                actions.Add(new("Accept Incoming", TakeTheirsCommand));
                actions.Add(new("Accept Combination", TakeBothCommand));
            }

            return actions;
        }
    }

    /// <summary>Action bar above this change in the current pane.</summary>
    public IReadOnlyList<MergeHeaderAction> YoursActions
    {
        get
        {
            if (!HasYoursChange)
            {
                return [];
            }

            var actions = new List<MergeHeaderAction> { new("Current", ToggleYoursCommand, IncludeYours && !IsManual, LineTone.Current) };
            if (IsConflict)
            {
                actions.Add(new("Accept Current", TakeYoursCommand));
                actions.Add(new("Accept Combination", TakeBothYoursFirstCommand));
            }

            return actions;
        }
    }

    /// <summary>Action bar above this change in the result pane.</summary>
    public IReadOnlyList<MergeHeaderAction> ResultActions
    {
        get
        {
            var actions = new List<MergeHeaderAction> { new(StatusText, null, null, ResultTone) };
            if (IsConflict && IsUndecided)
            {
                actions.Add(new("Accept Incoming", TakeTheirsCommand));
                actions.Add(new("Accept Current", TakeYoursCommand));
                actions.Add(new("Accept Both", TakeBothCommand));
            }

            if (!IsDefault)
            {
                actions.Add(new("Reset", ResetCommand));
            }

            return actions;
        }
    }

    /// <summary>The incoming side's lines for this region.</summary>
    public IReadOnlyList<string> TheirsLines => Kind switch
    {
        MergeChunkKind.Conflict => ConflictTheirs,
        MergeChunkKind.YoursOnly => Chunk.BaseLines ?? [],
        _ => Chunk.Lines,
    };

    /// <summary>The current side's lines for this region.</summary>
    public IReadOnlyList<string> YoursLines => Kind switch
    {
        MergeChunkKind.Conflict => ConflictYours,
        MergeChunkKind.TheirsOnly => Chunk.BaseLines ?? [],
        _ => Chunk.Lines,
    };

    /// <summary>What the result holds for this region given the current choice; manual regions are not computed.</summary>
    internal IReadOnlyList<string> ComputeLines()
    {
        var baseLines = Chunk.BaseLines ?? [];
        return Kind switch
        {
            MergeChunkKind.TheirsOnly => IncludeTheirs ? Chunk.Lines : baseLines,
            MergeChunkKind.YoursOnly => IncludeYours ? Chunk.Lines : baseLines,
            MergeChunkKind.Both => IncludeTheirs || IncludeYours ? Chunk.Lines : baseLines,
            _ => (IncludeTheirs, IncludeYours) switch
            {
                (true, true) => TheirsFirst ? [.. ConflictTheirs, .. ConflictYours] : [.. ConflictYours, .. ConflictTheirs],
                (true, false) => ConflictTheirs,
                (false, true) => ConflictYours,
                _ => baseLines,
            },
        };
    }

    private IReadOnlyList<string> ConflictTheirs => Chunk.TheirsLines ?? [];

    private IReadOnlyList<string> ConflictYours => Chunk.YoursLines ?? [];

    internal void MarkManual() => IsManual = true;

    internal void Set(bool theirs, bool yours, bool theirsFirst)
    {
        IsManual = false;
        TheirsFirst = theirsFirst;
        IncludeTheirs = theirs;
        IncludeYours = yours;
        OnPropertyChanged(nameof(IsDefault));
    }

    [RelayCommand]
    private void ToggleTheirs()
    {
        var theirs = !(IncludeTheirs && !IsManual);
        var yours = IncludeYours && !IsManual;
        Choose(theirs, yours, theirsFirst: !(theirs && yours));
    }

    [RelayCommand]
    private void ToggleYours()
    {
        var theirs = IncludeTheirs && !IsManual;
        var yours = !(IncludeYours && !IsManual);
        Choose(theirs, yours, theirsFirst: true);
    }

    [RelayCommand]
    private void TakeTheirs() => Choose(true, false, true);

    [RelayCommand]
    private void TakeYours() => Choose(false, true, true);

    [RelayCommand]
    private void TakeBoth() => Choose(true, true, true);

    [RelayCommand]
    private void TakeBothYoursFirst() => Choose(true, true, false);

    [RelayCommand]
    private void Reset()
    {
        var (theirs, yours, theirsFirst) = DefaultState();
        Choose(theirs, yours, theirsFirst);
    }

    private void Choose(bool theirs, bool yours, bool theirsFirst)
    {
        Set(theirs, yours, theirsFirst);
        _owner.OnChunkChoiceChanged(this);
    }

    private void ApplyDefault()
    {
        var (theirs, yours, theirsFirst) = DefaultState();
        TheirsFirst = theirsFirst;
        IncludeTheirs = theirs;
        IncludeYours = yours;
    }

    private (bool Theirs, bool Yours, bool TheirsFirst) DefaultState() => Kind switch
    {
        MergeChunkKind.TheirsOnly => (true, false, true),
        MergeChunkKind.YoursOnly => (false, true, true),
        MergeChunkKind.Both => (true, true, true),
        _ => (false, false, true),
    };
}
