namespace Workspace.Core.Settings;

/// <summary>Bound from the "Ui" configuration section.</summary>
public sealed class UiOptions
{
    public const string SectionName = "Ui";

    public AppTheme Theme { get; set; } = AppTheme.Dark;
}

public enum AppTheme
{
    Dark,
    Light,
    System,
}
