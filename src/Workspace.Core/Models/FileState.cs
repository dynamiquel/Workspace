namespace Workspace.Core.Models;

/// <summary>One file as reported by fstat.</summary>
/// <param name="ClientPath"><c>//client/...</c> form.</param>
/// <param name="LocalPath">OS path.</param>
/// <param name="OpenAction">edit/add/delete/move/add/move/delete/integrate/branch; null if not opened.</param>
/// <param name="OpenChange">0 = default; null if not opened.</param>
/// <param name="OtherOpenedBy"><c>user@client</c> entries.</param>
public sealed record FileState(
    string DepotPath,
    string? ClientPath,
    string? LocalPath,
    int? HaveRev,
    int? HeadRev,
    string? HeadAction,
    string? HeadType,
    int? HeadChange,
    string? OpenAction,
    int? OpenChange,
    string? OpenType,
    bool NeedsResolve,
    bool OurLock,
    bool LockedByOther,
    IReadOnlyList<string> OtherOpenedBy,
    string? MovedFrom)
{
    public bool IsOutdated => HaveRev is not null && HeadRev is not null && HaveRev < HeadRev
                              && HeadAction is not ("delete" or "move/delete");

    public bool IsOpened => OpenAction is not null;

    public bool IsSynced => HaveRev is not null;
}
