using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Workspace.Core.Settings;

namespace Workspace.Core.Tests.Settings;

public sealed class SettingsTests : IDisposable
{
    private static readonly TimeSpan ReloadTimeout = TimeSpan.FromSeconds(10);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "settings-" + Guid.NewGuid().ToString("N")[..12]);
    private readonly AppPaths _paths;
    private readonly List<Exception> _loadErrors = [];
    private ServiceProvider? _services;

    public SettingsTests()
    {
        _paths = AppPaths.Create(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services?.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task UpdateSection_VisibleThroughMonitorAfterReload()
    {
        var monitor = Monitor<UiState>();
        var changed = NextChange(monitor);

        await Writer().UpdateSectionAsync(UiState.SectionName, new UiState
        {
            SidePanelWidth = 321.5,
            ActiveActivity = "Pending",
            WindowMaximized = true,
            PinnedDocumentKeys = ["file://a", "cl:9"],
        }, CoreJsonContext.Default.UiState, Ct);

        var state = await changed.WaitAsync(ReloadTimeout, Ct);
        Assert.Equal(321.5, state.SidePanelWidth);
        Assert.Equal("Pending", state.ActiveActivity);
        Assert.True(state.WindowMaximized);
        Assert.Equal(["file://a", "cl:9"], state.PinnedDocumentKeys);
        Assert.Null(state.WindowWidth);
    }

    [Fact]
    public async Task UpdateSection_PreservesOtherSections()
    {
        File.WriteAllText(_paths.UserSettingsFile, """
            {
              // hand edit
              "Ui": { "Theme": "Light" },
              "Custom": { "Keep": [1, 2, 3] },
            }
            """);
        var monitor = Monitor<ConnectionsState>();
        var changed = NextChange(monitor);

        await Writer().UpdateSectionAsync(ConnectionsState.SectionName, Connections("a", "b"), CoreJsonContext.Default.ConnectionsState, Ct);

        var state = await changed.WaitAsync(ReloadTimeout, Ct);
        Assert.Equal(["a", "b"], state.Profiles.Select(p => p.Id));
        Assert.Equal("b", state.LastConnectionId);
        var root = ReadFile();
        Assert.Equal("Light", (string?)root["Ui"]!["Theme"]);
        Assert.Equal("[1,2,3]", root["Custom"]!["Keep"]!.ToJsonString());
        Assert.Equal("Light", _services!.GetRequiredService<IConfiguration>()["Ui:Theme"]);
    }

    [Fact]
    public async Task UpdateSection_ReplacesWholeSection()
    {
        var monitor = Monitor<ConnectionsState>();
        var writer = Writer();
        var first = NextChange(monitor);
        await writer.UpdateSectionAsync(ConnectionsState.SectionName, Connections("a", "b", "c"), CoreJsonContext.Default.ConnectionsState, Ct);
        await first.WaitAsync(ReloadTimeout, Ct);

        var second = NextChange(monitor);
        await writer.UpdateSectionAsync(ConnectionsState.SectionName, Connections("z"), CoreJsonContext.Default.ConnectionsState, Ct);

        var state = await second.WaitAsync(ReloadTimeout, Ct);
        Assert.Equal(["z"], state.Profiles.Select(p => p.Id));
    }

    [Fact]
    public async Task UpdateSection_ConcurrentWritesAllLand()
    {
        var writer = Writer();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            writer.UpdateSectionAsync("S" + i, new UiState { SidePanelWidth = i }, CoreJsonContext.Default.UiState, Ct)));

        var root = ReadFile();
        Assert.All(Enumerable.Range(0, 10), i => Assert.Equal(i, (double)root["S" + i]!["SidePanelWidth"]!));
        Assert.False(File.Exists(_paths.UserSettingsFile + ".tmp"));
    }

    [Fact]
    public async Task UpdateSection_CorruptFile_BackedUpThenReplaced()
    {
        File.WriteAllText(_paths.UserSettingsFile, "{ not json");

        await Writer().UpdateSectionAsync(UiState.SectionName, new UiState { LogPanelVisible = true }, CoreJsonContext.Default.UiState, Ct);

        Assert.Equal("{ not json", File.ReadAllText(_paths.UserSettingsFile + UserSettingsFile.BadFileSuffix));
        Assert.Equal([UiState.SectionName], ReadFile().Select(p => p.Key));
    }

    [Fact]
    public void Defaults_NoUserFile()
    {
        var p4 = Monitor<P4Options>().CurrentValue;
        var ui = Monitor<UiState>().CurrentValue;
        var connections = Monitor<ConnectionsState>().CurrentValue;

        Assert.Equal("p4", p4.P4Path);
        Assert.Equal(30, p4.PendingRefreshSeconds);
        Assert.Equal(300, p4.UnfocusedRefreshSeconds);
        Assert.Null(p4.DiffToolCommand);
        Assert.Empty(ui.PinnedDocumentKeys);
        Assert.Null(ui.SidePanelWidth);
        Assert.Empty(connections.Profiles);
    }

    [Fact]
    public void Defaults_AppSettingsMatchesP4Options()
    {
        var appSettings = Path.Combine(RepoRoot(), "src", "Workspace.Desktop", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(appSettings).Build();

        var section = configuration.GetSection(P4Options.SectionName);
        var bound = section.Get<P4Options>()!;

        var defaults = new P4Options();
        Assert.Equal(defaults.P4Path, bound.P4Path);
        Assert.Equal(defaults.EditorCommand, bound.EditorCommand);
        Assert.Equal(defaults.PendingRefreshSeconds, bound.PendingRefreshSeconds);
        Assert.Equal(defaults.UnfocusedRefreshSeconds, bound.UnfocusedRefreshSeconds);
        Assert.Equal(defaults.SyncParallelThreads, bound.SyncParallelThreads);
        Assert.Equal(defaults.MaxConcurrentCommands, bound.MaxConcurrentCommands);
        Assert.Equal(defaults.MaxCommandsPerSecond, bound.MaxCommandsPerSecond);
        Assert.Equal(defaults.CodeFontSize, bound.CodeFontSize);
        Assert.False(configuration.GetSection(ConnectionsState.SectionName).Exists());
        Assert.False(configuration.GetSection(UiState.SectionName).Exists());
    }

    [Fact]
    public void ServerLoadSettings_ClampedToSafeLimits()
    {
        File.WriteAllText(_paths.UserSettingsFile, """
            { "P4": { "PendingRefreshSeconds": 0, "UnfocusedRefreshSeconds": 1, "SyncParallelThreads": 500,
                      "MaxConcurrentCommands": 1000, "MaxCommandsPerSecond": -1 } }
            """);

        var p4 = Monitor<P4Options>().CurrentValue;

        Assert.Equal(P4Options.MinRefreshSeconds, p4.PendingRefreshSeconds);
        Assert.Equal(P4Options.MinUnfocusedRefreshSeconds, p4.UnfocusedRefreshSeconds);
        Assert.Equal(P4Options.MaxSyncParallelThreads, p4.SyncParallelThreads);
        Assert.Equal(P4Options.MaxConcurrentCommandsLimit, p4.MaxConcurrentCommands);
        Assert.Equal(1, p4.MaxCommandsPerSecond);
    }

    [Fact]
    public void QuarantineIfCorrupt_MovesBadFile_DefaultsApply()
    {
        File.WriteAllText(_paths.UserSettingsFile, "[\"not an object\"]");

        Assert.True(UserSettingsFile.QuarantineIfCorrupt(_paths.UserSettingsFile));

        Assert.False(File.Exists(_paths.UserSettingsFile));
        Assert.Equal("[\"not an object\"]", File.ReadAllText(_paths.UserSettingsFile + UserSettingsFile.BadFileSuffix));
        Assert.Equal(30, Monitor<P4Options>().CurrentValue.PendingRefreshSeconds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ /* comment */ \"P4\": { \"P4Path\": \"/opt/p4\", }, }")]
    public void QuarantineIfCorrupt_LeavesReadableFile(string? content)
    {
        if (content is not null)
        {
            File.WriteAllText(_paths.UserSettingsFile, content);
        }

        Assert.False(UserSettingsFile.QuarantineIfCorrupt(_paths.UserSettingsFile));

        Assert.Equal(content is not null, File.Exists(_paths.UserSettingsFile));
        Assert.False(File.Exists(_paths.UserSettingsFile + UserSettingsFile.BadFileSuffix));
    }

    [Fact]
    public async Task CorruptEditWhileRunning_DoesNotThrow_ServesDefaults()
    {
        File.WriteAllText(_paths.UserSettingsFile, "{ \"P4\": { \"PendingRefreshSeconds\": 45 } }");
        var monitor = Monitor<P4Options>();
        Assert.Equal(45, monitor.CurrentValue.PendingRefreshSeconds);
        var changed = NextChange(monitor);

        File.WriteAllText(_paths.UserSettingsFile, "{ broken");

        // The JSON provider clears its data on a failed reload, so defaults apply until the file is fixed.
        var options = await changed.WaitAsync(ReloadTimeout, Ct);
        Assert.Equal(30, options.PendingRefreshSeconds);
        Assert.NotEmpty(_loadErrors);
    }

    private IOptionsMonitor<T> Monitor<T>()
        where T : class => Services().GetRequiredService<IOptionsMonitor<T>>();

    private ISettingsWriter Writer() => Services().GetRequiredService<ISettingsWriter>();

    /// <summary>The app's layering: defaults first, then the user file with reload and ignore-on-error.</summary>
    private ServiceProvider Services()
    {
        if (_services is not null)
        {
            return _services;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["P4:PendingRefreshSeconds"] = "30" })
            .AddJsonFile(source =>
            {
                source.Path = _paths.UserSettingsFile;
                source.Optional = true;
                source.ReloadOnChange = true;
                source.ResolveFileProvider();
                source.OnLoadException = context =>
                {
                    lock (_loadErrors)
                    {
                        _loadErrors.Add(context.Exception);
                    }

                    context.Ignore = true;
                };
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(_paths)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddWorkspaceCore(configuration);
        _services = services.BuildServiceProvider();
        return _services;
    }

    private static Task<T> NextChange<T>(IOptionsMonitor<T> monitor)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable? subscription = null;
        subscription = monitor.OnChange(value =>
        {
            completion.TrySetResult(value);
            subscription?.Dispose();
        });
        return completion.Task;
    }

    private JsonObject ReadFile() => (JsonObject)JsonNode.Parse(File.ReadAllText(_paths.UserSettingsFile))!;

    private static ConnectionsState Connections(params string[] ids) => new()
    {
        Profiles = [.. ids.Select(id => new ConnectionProfile { Id = id, Port = "ssl:perforce:1666", User = "me", LastClient = id + "-ws" })],
        LastConnectionId = ids[^1],
    };

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Workspace.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Workspace.slnx not found above " + AppContext.BaseDirectory);
    }
}
