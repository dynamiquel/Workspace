using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Settings;

namespace Workspace.ViewModels.Dialogs;

/// <summary>
/// Settings dialog: every P4Options field plus the theme. Saves one section at a time through
/// <see cref="ISettingsWriter"/>, so the reload-on-change source updates the live options monitors.
/// </summary>
public sealed partial class SettingsDialogViewModel : DialogViewModel<bool>
{
    private readonly IOptionsMonitor<P4Options> _p4;
    private readonly IOptionsMonitor<UiOptions> _ui;
    private readonly ISettingsWriter _writer;
    private readonly IP4VersionProbe _probe;
    private readonly ILogger<SettingsDialogViewModel> _logger;

    public SettingsDialogViewModel(
        IOptionsMonitor<P4Options> p4,
        IOptionsMonitor<UiOptions> ui,
        ISettingsWriter writer,
        IP4VersionProbe probe,
        ILogger<SettingsDialogViewModel> logger)
    {
        _p4 = p4;
        _ui = ui;
        _writer = writer;
        _probe = probe;
        _logger = logger;

        var current = p4.CurrentValue;
        P4Path = current.P4Path;
        EnvironmentText = FormatEnvironment(current.Environment);
        EditorCommand = current.EditorCommand;
        DiffToolCommand = current.DiffToolCommand ?? "";
        MergeToolCommand = current.MergeToolCommand ?? "";
        PendingRefreshSeconds = current.PendingRefreshSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        UnfocusedRefreshSeconds = current.UnfocusedRefreshSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SyncParallelThreads = current.SyncParallelThreads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MaxConcurrentCommands = current.MaxConcurrentCommands.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MaxCommandsPerSecond = current.MaxCommandsPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CodeFontFamily = current.CodeFontFamily ?? "";
        CodeFontSize = current.CodeFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Theme = ui.CurrentValue.Theme;
    }

    public override string Title => "Settings";

    public IReadOnlyList<AppTheme> Themes { get; } = [.. Enum.GetValues<AppTheme>()];

    [ObservableProperty]
    public partial string P4Path { get; set; }

    /// <summary>One <c>NAME=value</c> per line; a bare NAME removes that variable for every p4 process.</summary>
    [ObservableProperty]
    public partial string EnvironmentText { get; set; }

    [ObservableProperty]
    public partial string EditorCommand { get; set; }

    [ObservableProperty]
    public partial string DiffToolCommand { get; set; }

    [ObservableProperty]
    public partial string MergeToolCommand { get; set; }

    [ObservableProperty]
    public partial string PendingRefreshSeconds { get; set; }

    [ObservableProperty]
    public partial string UnfocusedRefreshSeconds { get; set; }

    [ObservableProperty]
    public partial string SyncParallelThreads { get; set; }

    [ObservableProperty]
    public partial string MaxConcurrentCommands { get; set; }

    [ObservableProperty]
    public partial string MaxCommandsPerSecond { get; set; }

    [ObservableProperty]
    public partial string CodeFontFamily { get; set; }

    [ObservableProperty]
    public partial string CodeFontSize { get; set; }

    [ObservableProperty]
    public partial AppTheme Theme { get; set; }

    [ObservableProperty]
    public partial string? VersionText { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    partial void OnP4PathChanged(string value)
    {
        VersionText = null;
        Error = null;
    }

    [RelayCommand]
    private async Task TestAsync(CancellationToken ct)
    {
        Error = null;
        VersionText = null;
        if (P4Path.Trim() is not { Length: > 0 } path)
        {
            Error = "Enter the p4 executable.";
            return;
        }

        IsBusy = true;
        try
        {
            VersionText = await Task.Run(() => _probe.GetVersionAsync(path, ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Log.ProbeFailed(_logger, path, e);
            Error = $"p4 -V failed: {e.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync(CancellationToken ct)
    {
        Error = null;
        if (!TryBuildOptions(out var p4, out var ui))
        {
            return;
        }

        var executableChanged = !string.Equals(p4.P4Path, _p4.CurrentValue.P4Path, StringComparison.Ordinal);
        IsBusy = true;
        try
        {
            if (executableChanged)
            {
                // A bad path must not be persisted; the test button runs the same probe on demand.
                VersionText = await Task.Run(() => _probe.GetVersionAsync(p4.P4Path, ct), ct);
            }

            await _writer.UpdateSectionAsync(P4Options.SectionName, p4, CoreJsonContext.Default.P4Options, ct);
            await _writer.UpdateSectionAsync(UiOptions.SectionName, ui, CoreJsonContext.Default.UiOptions, ct);
            Close(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Log.SaveFailed(_logger, e);
            Error = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    private bool TryBuildOptions(out P4Options p4, out UiOptions ui)
    {
        p4 = new P4Options();
        ui = new UiOptions();
        if (P4Path.Trim().Length == 0)
        {
            Error = "Enter the p4 executable.";
            return false;
        }

        if (!TryReadInt(PendingRefreshSeconds, "Pending refresh seconds", P4Options.MinRefreshSeconds, 86_400, out var pending)
            || !TryReadInt(UnfocusedRefreshSeconds, "Unfocused refresh seconds", P4Options.MinUnfocusedRefreshSeconds, 86_400, out var unfocused)
            || !TryReadInt(SyncParallelThreads, "Sync parallel threads", 0, P4Options.MaxSyncParallelThreads, out var threads)
            || !TryReadInt(MaxConcurrentCommands, "Concurrent p4 commands", 1, P4Options.MaxConcurrentCommandsLimit, out var concurrent)
            || !TryReadInt(MaxCommandsPerSecond, "p4 commands per second", 1, P4Options.MaxCommandsPerSecondLimit, out var perSecond)
            || !TryReadDouble(CodeFontSize, "Code font size", 6, 72, out var fontSize))
        {
            return false;
        }

        if (!TryParseEnvironment(EnvironmentText, out var environment))
        {
            return false;
        }

        p4 = new P4Options
        {
            P4Path = P4Path.Trim(),
            Environment = environment,
            EditorCommand = EditorCommand.Trim(),
            DiffToolCommand = NullIfBlank(DiffToolCommand),
            MergeToolCommand = NullIfBlank(MergeToolCommand),
            PendingRefreshSeconds = pending,
            UnfocusedRefreshSeconds = unfocused,
            SyncParallelThreads = threads,
            MaxConcurrentCommands = concurrent,
            MaxCommandsPerSecond = perSecond,
            CodeFontFamily = NullIfBlank(CodeFontFamily),
            CodeFontSize = fontSize,
        };
        p4.ApplySafetyLimits();
        ui = new UiOptions { Theme = Theme };
        return true;
    }

    private bool TryReadInt(string text, string label, int min, int max, out int value)
    {
        value = 0;
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer,
                          System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            Error = $"{label} must be a whole number.";
            return false;
        }

        if (value < min || value > max)
        {
            Error = $"{label} must be between {min} and {max}.";
            return false;
        }

        return true;
    }

    private bool TryReadDouble(string text, string label, double min, double max, out double value)
    {
        value = 0;
        if (!double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                             System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            Error = $"{label} must be a number.";
            return false;
        }

        if (value < min || value > max)
        {
            Error = $"{label} must be between {min} and {max}.";
            return false;
        }

        return true;
    }

    private bool TryParseEnvironment(string text, out Dictionary<string, string?> environment)
    {
        environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var equals = line.IndexOf('=');
            var name = (equals < 0 ? line : line[..equals]).Trim();
            if (name.Length == 0)
            {
                Error = "Every environment line needs a variable name.";
                return false;
            }

            environment[name] = equals < 0 ? null : line[(equals + 1)..];
        }

        return true;
    }

    private static string FormatEnvironment(IReadOnlyDictionary<string, string?> environment) =>
        string.Join(Environment.NewLine, environment.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => pair.Value is null ? pair.Key : $"{pair.Key}={pair.Value}"));

    private static string? NullIfBlank(string value) => value.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "p4 -V failed for {Path}")]
        public static partial void ProbeFailed(ILogger logger, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the settings failed")]
        public static partial void SaveFailed(ILogger logger, Exception exception);
    }
}
