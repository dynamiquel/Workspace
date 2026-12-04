using Avalonia;
using Workspace.UI;

namespace Workspace.Desktop;

internal static class Program
{
    // No Avalonia or SynchronizationContext-dependent code before StartWithClassicDesktopLifetime.
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = BuildAvaloniaApp();
        builder.StartWithClassicDesktopLifetime(args);
        (builder.Instance as App)?.StopHost();
    }

    // Also used by the XAML previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
