namespace Workspace.Core.Services;

/// <summary>What a write changed, so interested panels refresh.</summary>
public abstract record ChangeScope
{
    /// <summary>Pending changelist list or files.</summary>
    public sealed record Pending : ChangeScope;

    public sealed record Files(IReadOnlyList<string> DepotPaths) : ChangeScope;

    /// <summary>A sync changed have revisions.</summary>
    public sealed record Have : ChangeScope;

    /// <summary>Submitted changelist list.</summary>
    public sealed record Submitted : ChangeScope;

    /// <summary>Connection, client or stream switched.</summary>
    public sealed record Connection : ChangeScope;
}
