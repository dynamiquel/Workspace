namespace Workspace.Core.Settings;

/// <summary>
/// Layout restored across restarts, section <c>UiState</c>. Plain values only (no Avalonia types); null means
/// "use the layout default". User settings only, never in appsettings.json.
/// </summary>
public sealed class UiState
{
    public const string SectionName = "UiState";

    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

    public double? SidePanelWidth { get; set; }

    public bool SidePanelCollapsed { get; set; }

    public double? LogPanelHeight { get; set; }

    public bool LogPanelVisible { get; set; }

    /// <summary>Explorer, Pending or Submitted.</summary>
    public string? ActiveActivity { get; set; }

    /// <summary>Workspace or Depot.</summary>
    public string? ExplorerMode { get; set; }

    /// <summary>Workspace view: include files on disk that the depot does not know.</summary>
    public bool ShowLocalOnlyFiles { get; set; }

    /// <summary>File document history height as a fraction of the whole document; null uses the default.</summary>
    public double? FileDocumentHistoryRatio { get; set; }

    /// <summary><c>IDocumentViewModel.Key</c> of each pinned tab, in tab order.</summary>
    public List<string> PinnedDocumentKeys { get; set; } = [];
}
