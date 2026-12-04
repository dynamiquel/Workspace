namespace Workspace.Core;

/// <summary>Per-user locations for settings, cache, logs and temp files.</summary>
public sealed class AppPaths
{
    public const string DataRootEnvironmentVariable = "WORKSPACE_DATA_ROOT";

    private AppPaths(string root)
    {
        Root = root;
        UserSettingsFile = Path.Combine(root, "settings.json");
        CacheDirectory = Path.Combine(root, "cache");
        LogsDirectory = Path.Combine(root, "logs");
        ExtensionsDirectory = Path.Combine(root, "extensions");
        TempDirectory = Path.Combine(Path.GetTempPath(), "Workspace", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public string Root { get; }
    public string UserSettingsFile { get; }
    public string CacheDirectory { get; }
    public string LogsDirectory { get; }
    public string ExtensionsDirectory { get; }
    public string TempDirectory { get; }

    /// <summary>Uses <paramref name="rootOverride"/>, else WORKSPACE_DATA_ROOT, else the OS app-data folder.</summary>
    public static AppPaths Create(string? rootOverride = null)
    {
        var root = rootOverride
            ?? Environment.GetEnvironmentVariable(DataRootEnvironmentVariable)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Workspace");

        var paths = new AppPaths(Path.GetFullPath(root));
        Directory.CreateDirectory(paths.Root);
        return paths;
    }
}
