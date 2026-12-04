using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Settings;
using Workspace.Core.Util;
using Workspace.ViewModels.Services;

namespace Workspace.UI.Services;

/// <summary>
/// Clipboard, file manager, browser and external editor. Call on the UI thread; processes start on the
/// thread pool (PATH lookup touches the disk) and a failure shows an error toast.
/// </summary>
public sealed partial class AvaloniaPlatformService(
    IOptionsMonitor<P4Options> options,
    IToastService toasts,
    ILogger<AvaloniaPlatformService> logger) : IPlatformService
{
    public async Task CopyTextAsync(string text)
    {
        var clipboard = MainWindow()?.Clipboard ?? throw new InvalidOperationException("The clipboard is not available.");
        await clipboard.SetTextAsync(text);
    }

    public void RevealInFileManager(string localPath) =>
        StartInBackground("show the file", () => PlatformShell.CreateRevealStartInfo(localPath));

    public void OpenFolder(string folder) => StartInBackground("open the folder", () =>
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(e.Message, e);
        }

        return PlatformShell.CreateOpenFolderStartInfo(folder);
    });

    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"Only http and https links can be opened: {url}", nameof(url));
        }

        StartInBackground("open the link", () => new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    public void OpenInEditor(string localPath, int? line)
    {
        var command = PlatformShell.ExpandEditorCommand(options.CurrentValue.EditorCommand, localPath, line);
        StartInBackground("open the editor", () => PlatformShell.CreateStartInfo(command));
    }

    public void OpenInDiffTool(string leftPath, string rightPath)
    {
        var command = PlatformShell.ExpandDiffCommand(options.CurrentValue.DiffToolCommand ?? "", leftPath, rightPath);
        StartInBackground("open the diff tool", () => PlatformShell.CreateStartInfo(command));
    }

    private void StartInBackground(string action, Func<ProcessStartInfo> createStartInfo) => _ = Task.Run(() =>
    {
        try
        {
            PlatformShell.StartDetached(createStartInfo());
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            LogStartFailed(logger, action, e);
            toasts.Show($"Could not {action}: {e.Message}", ToastKind.Error);
        }
    });

    private static TopLevel? MainWindow() =>
        (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not {Action}")]
    private static partial void LogStartFailed(ILogger logger, string action, Exception exception);
}
