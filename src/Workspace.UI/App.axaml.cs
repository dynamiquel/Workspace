using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Logging;
using Workspace.Core.Settings;
using Workspace.Core.Util;
using Workspace.UI.Views;
using Workspace.ViewModels;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Shell;

namespace Workspace.UI;

/// <summary>Avalonia application and owner of the .NET generic host (DI, logging, configuration).</summary>
public partial class App : Application
{
    private IHost? _host;
    private IDisposable? _themeSubscription;
    private ILogger<App>? _logger;
    private string? _quarantinedSettingsFile;

    public IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("The host has not been built yet.");

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (Design.IsDesignMode)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        UiThreadGuard.IsUiThread = Dispatcher.UIThread.CheckAccess;

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Workspace",
            ContentRootPath = AppContext.BaseDirectory,
            Args = CommandLineArgs,
#if DEBUG
            EnvironmentName = Environments.Development,
#endif
        });

        ConfigureHost(builder);
        _host = builder.Build();
        _logger = Services.GetRequiredService<ILogger<App>>();
        if (_quarantinedSettingsFile is not null)
        {
            LogSettingsQuarantined(_logger, _quarantinedSettingsFile);
        }

        HookUnhandledExceptions();
        DataTemplates.Add(Services.GetRequiredService<ViewLocator>());
        WatchTheme(Services.GetRequiredService<IOptionsMonitor<UiOptions>>());

        _host.Start();
        PrepareTempDirectory(Services.GetRequiredService<AppPaths>());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var shell = Services.GetRequiredService<ShellViewModel>();
            var window = new MainWindow { DataContext = shell };
            // Connect once the window is up, so login and connection dialogs have an owner.
            window.Opened += OnMainWindowOpened;
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async void OnMainWindowOpened(object? sender, EventArgs e)
    {
        ((Window)sender!).Opened -= OnMainWindowOpened;
        try
        {
            await Services.GetRequiredService<ShellViewModel>().StartAsync();
        }
        catch (Exception ex)
        {
            LogStartupFailed(_logger!, ex);
            Services.GetRequiredService<IToastService>().Show($"Could not start the session: {ex.Message}", ToastKind.Error);
        }
    }

    /// <summary>Stops hosted services. Called by Program after the UI loop has exited.</summary>
    public void StopHost()
    {
        if (_host is null)
        {
            return;
        }

        _themeSubscription?.Dispose();
        var paths = Services.GetRequiredService<AppPaths>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // The dispatcher has already shut down, so blocking here cannot deadlock the UI.
        _host.StopAsync(timeout.Token).GetAwaiter().GetResult();
        _host.Dispose();
        _host = null;
        TempDirectories.DeleteOwn(paths);
    }

    protected virtual string[] CommandLineArgs => Environment.GetCommandLineArgs()[1..];

    protected virtual AppPaths CreateAppPaths(IConfiguration configuration) => AppPaths.Create(configuration["DataRoot"]);

    /// <summary>Configuration, logging and service registration. Order: appsettings, user settings, env, command line.</summary>
    protected virtual void ConfigureHost(HostApplicationBuilder builder)
    {
        var paths = CreateAppPaths(builder.Configuration);
        if (UserSettingsFile.QuarantineIfCorrupt(paths.UserSettingsFile))
        {
            _quarantinedSettingsFile = paths.UserSettingsFile;
        }

        AddUserSettingsFile(builder.Configuration, paths.UserSettingsFile);

        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        builder.Logging.Services.AddSingleton<ILoggerProvider, FileLoggerProvider>();

        builder.Services
            .AddSingleton(paths)
            .AddWorkspaceCore(builder.Configuration)
            .AddWorkspaceViewModels()
            .AddWorkspaceUi();
    }

    // Insert after the appsettings files so environment variables and command line still win.
    private void AddUserSettingsFile(ConfigurationManager configuration, string path)
    {
        var source = new JsonConfigurationSource
        {
            Path = path,
            Optional = true,
            ReloadOnChange = true,
            // A bad hand edit while running must not crash; the provider then serves defaults until it is fixed.
            OnLoadException = context =>
            {
                if (_logger is not null)
                {
                    LogSettingsLoadFailed(_logger, path, context.Exception);
                }

                context.Ignore = true;
            },
        };
        source.ResolveFileProvider();

        var sources = configuration.Sources;
        var lastJson = -1;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i] is JsonConfigurationSource)
            {
                lastJson = i;
            }
        }

        sources.Insert(lastJson + 1, source);
    }

    private void WatchTheme(IOptionsMonitor<UiOptions> options)
    {
        ApplyTheme(options.CurrentValue.Theme);
        _themeSubscription = options.OnChange(o => Dispatcher.UIThread.Post(() => ApplyTheme(o.Theme)));
    }

    private void ApplyTheme(AppTheme theme) => RequestedThemeVariant = theme switch
    {
        AppTheme.Light => ThemeVariant.Light,
        AppTheme.System => ThemeVariant.Default,
        _ => ThemeVariant.Dark,
    };

    // Deleting old folders can be slow; nothing needs the temp folder during startup.
    private void PrepareTempDirectory(AppPaths paths) => _ = Task.Run(() =>
    {
        try
        {
            TempDirectories.Prepare(paths);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogTempDirectoryFailed(_logger!, paths.TempDirectory, e);
        }
    });

    private void HookUnhandledExceptions()
    {
        var toasts = Services.GetRequiredService<IToastService>();
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            LogUnhandledUiException(_logger!, e.Exception);
            e.Handled = true;
            toasts.Show($"Something went wrong: {e.Exception.Message}", ToastKind.Error);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogUnobservedTaskException(_logger!, e.Exception);
            e.SetObserved();
            toasts.Show($"Something went wrong: {(e.Exception.InnerException ?? e.Exception).Message}", ToastKind.Error);
        };
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Starting the session failed")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not prepare the temp folder {Path}")]
    private static partial void LogTempDirectoryFailed(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on the UI thread")]
    private static partial void LogUnhandledUiException(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unobserved task exception")]
    private static partial void LogUnobservedTaskException(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings file {Path} was not valid JSON; moved it to .bad and using defaults")]
    private static partial void LogSettingsQuarantined(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load settings file {Path}; using defaults until it is fixed")]
    private static partial void LogSettingsLoadFailed(ILogger logger, string path, Exception exception);
}
