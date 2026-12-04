using Avalonia;
using Avalonia.Headless;
using Microsoft.Extensions.Configuration;
using Workspace.Core;
using Workspace.UI;

[assembly: AvaloniaTestApplication(typeof(Workspace.UI.Tests.TestApp))]

namespace Workspace.UI.Tests;

/// <summary>The real App and host, with an isolated data folder and no command line.</summary>
public sealed class TestApp : App
{
    public static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "Workspace.UI.Tests", Guid.NewGuid().ToString("N"));

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    protected override string[] CommandLineArgs => [];

    public const string CorruptSettings = "{ \"Ui\": { broken";

    protected override AppPaths CreateAppPaths(IConfiguration configuration)
    {
        var paths = AppPaths.Create(DataRoot);
        // Every run starts from a corrupt settings file, so startup recovery is exercised.
        File.WriteAllText(paths.UserSettingsFile, CorruptSettings);
        return paths;
    }
}
