namespace Workspace.Core.Settings;

/// <summary>Perforce and tool settings, section <c>P4</c>.</summary>
public sealed class P4Options
{
    public const string SectionName = "P4";

    public const int MinRefreshSeconds = 10;
    public const int MinUnfocusedRefreshSeconds = 60;
    public const int MaxSyncParallelThreads = 8;
    public const int MaxConcurrentCommandsLimit = 16;
    public const int MaxCommandsPerSecondLimit = 50;

    /// <summary>p4 executable; a bare name is looked up on PATH.</summary>
    public string P4Path { get; set; } = "p4";

    /// <summary>Extra environment variables for every p4 process. A null value removes the variable.</summary>
    public Dictionary<string, string?> Environment { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens a file at a line; <c>{file}</c> and <c>{line}</c> are expanded.</summary>
    public string EditorCommand { get; set; } = "code -g \"{file}:{line}\"";

    /// <summary>External diff tool with <c>{left}</c> and <c>{right}</c>; null hides "Open in diff tool".</summary>
    public string? DiffToolCommand { get; set; }

    /// <summary>External merge tool with <c>{base}</c>, <c>{theirs}</c>, <c>{yours}</c> and <c>{merged}</c>; null uses the built-in merge only.</summary>
    public string? MergeToolCommand { get; set; }

    /// <summary>At least <see cref="MinRefreshSeconds"/>.</summary>
    public int PendingRefreshSeconds { get; set; } = 30;

    /// <summary>Refresh interval while the window is not focused; at least <see cref="MinUnfocusedRefreshSeconds"/>.</summary>
    public int UnfocusedRefreshSeconds { get; set; } = 300;

    /// <summary>Threads for <c>sync --parallel</c> (each is a server connection); 0 or 1 is off.</summary>
    public int SyncParallelThreads { get; set; }

    /// <summary>p4 processes (server connections) running at once, app-wide. Read at startup.</summary>
    public int MaxConcurrentCommands { get; set; } = 6;

    /// <summary>p4 processes started per second, app-wide, after a burst of the same size. Read at startup.</summary>
    public int MaxCommandsPerSecond { get; set; } = 20;

    /// <summary>Null uses JetBrains Mono.</summary>
    public string? CodeFontFamily { get; set; }

    public double CodeFontSize { get; set; } = 13;

    /// <summary>Clamps every value that controls server load, so a bad setting cannot flood the server.</summary>
    public void ApplySafetyLimits()
    {
        PendingRefreshSeconds = Math.Max(PendingRefreshSeconds, MinRefreshSeconds);
        UnfocusedRefreshSeconds = Math.Max(UnfocusedRefreshSeconds, Math.Max(PendingRefreshSeconds, MinUnfocusedRefreshSeconds));
        SyncParallelThreads = Math.Clamp(SyncParallelThreads, 0, MaxSyncParallelThreads);
        MaxConcurrentCommands = Math.Clamp(MaxConcurrentCommands, 1, MaxConcurrentCommandsLimit);
        MaxCommandsPerSecond = Math.Clamp(MaxCommandsPerSecond, 1, MaxCommandsPerSecondLimit);
    }
}
