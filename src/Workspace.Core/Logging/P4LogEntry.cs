namespace Workspace.Core.Logging;

/// <summary>One line of the log panel. <see cref="Sequence"/> increases by one per entry, so entries are contiguous.</summary>
public sealed record P4LogEntry(long Sequence, DateTimeOffset Time, P4LogEntryKind Kind, string Text)
{
    /// <summary>The runner's id for a <see cref="P4LogEntryKind.Command"/> entry.</summary>
    public long CommandId { get; init; }

    /// <summary>Null while the command runs.</summary>
    public TimeSpan? Duration { get; init; }

    public int? Records { get; init; }

    /// <summary>-1 when the process was stopped (cancelled, or a login/trust/connect failure).</summary>
    public int? ExitCode { get; init; }

    /// <summary>The first error, plus how many more there were.</summary>
    public string? ErrorText { get; init; }

    public bool IsRunning => Kind == P4LogEntryKind.Command && Duration is null;

    public bool IsError => Kind == P4LogEntryKind.ToolError || ErrorText is not null || ExitCode is > 0;
}
