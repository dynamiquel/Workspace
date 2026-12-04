using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Dialogs;

public sealed class SettingsDialogViewModelTests
{
    private readonly TestOptionsMonitor<P4Options> _p4 = new(new P4Options
    {
        P4Path = "/opt/p4/bin/p4",
        Environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["P4CONFIG"] = "workspace",
            ["P4IGNORE"] = null,
        },
        EditorCommand = "code -g \"{file}:{line}\"",
        PendingRefreshSeconds = 45,
        UnfocusedRefreshSeconds = 600,
        CodeFontSize = 14,
    });
    private readonly TestOptionsMonitor<UiOptions> _ui = new(new UiOptions { Theme = AppTheme.Light });
    private readonly RecordingSettingsWriter _writer = new();
    private readonly FakeVersionProbe _probe = new();

    [Fact]
    public void Constructor_LoadsEveryField()
    {
        var vm = Create();

        Assert.Equal("/opt/p4/bin/p4", vm.P4Path);
        Assert.Equal("P4CONFIG=workspace" + Environment.NewLine + "P4IGNORE", vm.EnvironmentText);
        Assert.Equal("45", vm.PendingRefreshSeconds);
        Assert.Equal("600", vm.UnfocusedRefreshSeconds);
        Assert.Equal("14", vm.CodeFontSize);
        Assert.Equal(AppTheme.Light, vm.Theme);
        Assert.Null(vm.VersionText);
    }

    [Fact]
    public async Task Test_ShowsTheVersion()
    {
        _probe.Version = "Perforce - test";
        var vm = Create();
        vm.P4Path = "/usr/local/bin/p4";

        await vm.TestCommand.ExecuteAsync(null);

        Assert.Equal("Perforce - test", vm.VersionText);
        Assert.Equal(["/usr/local/bin/p4"], _probe.Requests);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task Test_Failure_ShowsAnError()
    {
        _probe.Failure = new P4Exception(P4ErrorKind.Generic, "No such file");
        var vm = Create();

        await vm.TestCommand.ExecuteAsync(null);

        Assert.Null(vm.VersionText);
        Assert.Contains("No such file", vm.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WritesBothSectionsAndCloses()
    {
        var vm = Create();
        vm.P4Path = "/opt/p4/bin/p4";
        vm.EnvironmentText = "P4CONFIG=other" + Environment.NewLine + "P4IGNORE";
        vm.EditorCommand = "code -g \"{file}:{line}\"";
        vm.PendingRefreshSeconds = "30";
        vm.UnfocusedRefreshSeconds = "300";
        vm.SyncParallelThreads = "4";
        vm.MaxConcurrentCommands = "5";
        vm.MaxCommandsPerSecond = "15";
        vm.CodeFontFamily = "Fira Code";
        vm.CodeFontSize = "15.5";
        vm.Theme = AppTheme.System;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsClosed);
        Assert.True(vm.Result);
        var p4 = Assert.Single(_writer.WritesOf<P4Options>(P4Options.SectionName));
        Assert.Equal("/opt/p4/bin/p4", p4.P4Path);
        Assert.Equal("other", p4.Environment["P4CONFIG"]);
        Assert.Null(p4.Environment["P4IGNORE"]);
        Assert.Equal(4, p4.SyncParallelThreads);
        Assert.Equal(5, p4.MaxConcurrentCommands);
        Assert.Equal(15, p4.MaxCommandsPerSecond);
        Assert.Equal("Fira Code", p4.CodeFontFamily);
        Assert.Equal(15.5, p4.CodeFontSize);
        var ui = Assert.Single(_writer.WritesOf<UiOptions>(UiOptions.SectionName));
        Assert.Equal(AppTheme.System, ui.Theme);
        Assert.Empty(_probe.Requests);
    }

    [Fact]
    public async Task Save_ChangedP4Path_ValidatesBeforeWriting()
    {
        var vm = Create();
        vm.P4Path = "/new/p4";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["/new/p4"], _probe.Requests);
        Assert.True(vm.IsClosed);
        Assert.Single(_writer.WritesOf<P4Options>(P4Options.SectionName));
    }

    [Fact]
    public async Task Save_ChangedP4PathThatFails_DoesNotWrite()
    {
        _probe.Failure = new P4Exception(P4ErrorKind.Generic, "Could not start p4");
        var vm = Create();
        vm.P4Path = "/missing/p4";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Contains("Could not start p4", vm.Error, StringComparison.Ordinal);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task Save_InvalidPendingRefresh_ShowsAnError()
    {
        var vm = Create();
        vm.PendingRefreshSeconds = "0";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Contains("Pending refresh", vm.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task Save_InvalidSyncThreads_ShowsAnError()
    {
        var vm = Create();
        vm.SyncParallelThreads = "99";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Contains("Sync parallel", vm.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task Save_InvalidCodeFontSize_ShowsAnError()
    {
        var vm = Create();
        vm.CodeFontSize = "nope";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Contains("Code font", vm.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task Save_InvalidEnvironmentLine_ShowsAnError()
    {
        var vm = Create();
        vm.EnvironmentText = "=value";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Contains("variable name", vm.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task Save_ClampsValuesThroughTheOptionsSafetyLimits()
    {
        var vm = Create();
        vm.PendingRefreshSeconds = "120";
        vm.UnfocusedRefreshSeconds = "60";

        await vm.SaveCommand.ExecuteAsync(null);

        var p4 = Assert.Single(_writer.WritesOf<P4Options>(P4Options.SectionName));
        Assert.Equal(120, p4.PendingRefreshSeconds);
        Assert.Equal(120, p4.UnfocusedRefreshSeconds);
    }

    private SettingsDialogViewModel Create() =>
        new(_p4, _ui, _writer, _probe, NullLogger<SettingsDialogViewModel>.Instance);
}
