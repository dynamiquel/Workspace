using Microsoft.Extensions.Logging;
using Workspace.Core.Logging;

namespace Workspace.Core.Tests.Logging;

public sealed class FileLoggerProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "logs-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Log_WritesDailyFileWithLevelCategoryAndException()
    {
        var time = new LocalTime(new DateTimeOffset(2026, 3, 9, 14, 5, 6, 789, TimeSpan.Zero));
        var provider = new FileLoggerProvider(_directory, time);
        var logger = provider.CreateLogger("Workspace.Test");

        logger.LogWarning(new InvalidOperationException("boom"), "Hello {Name}", "world");
        provider.Dispose();
        await provider.Completion.WaitAsync(Ct);

        var text = await File.ReadAllTextAsync(Path.Combine(_directory, "workspace-20260309.log"), Ct);
        Assert.StartsWith("2026-03-09 14:05:06.789 [WRN] Workspace.Test: Hello world\n", text, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: boom", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewDay_StartsNewFileAndKeepsNewestSeven()
    {
        Directory.CreateDirectory(_directory);
        for (var day = 1; day <= 9; day++)
        {
            await File.WriteAllTextAsync(Path.Combine(_directory, $"workspace-202603{day:00}.log"), "old\n", Ct);
        }

        var time = new LocalTime(new DateTimeOffset(2026, 3, 10, 23, 59, 0, TimeSpan.Zero));
        var provider = new FileLoggerProvider(_directory, time);
        var logger = provider.CreateLogger("Test");
        logger.LogInformation("before midnight");
        await WaitForFileAsync("workspace-20260310.log");
        time.Now = time.Now.AddMinutes(2);
        logger.LogInformation("after midnight");
        provider.Dispose();
        await provider.Completion.WaitAsync(Ct);

        var files = Directory.GetFiles(_directory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(FileLoggerProvider.RetainedFiles, files.Count);
        Assert.Equal("workspace-20260305.log", files[0]);
        Assert.Equal("workspace-20260311.log", files[^1]);
        Assert.Contains("after midnight", await File.ReadAllTextAsync(Path.Combine(_directory, "workspace-20260311.log"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var provider = new FileLoggerProvider(_directory, TimeProvider.System);
        provider.CreateLogger("Test").LogInformation("one line");

        provider.Dispose();
        provider.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task WaitForFileAsync(string name)
    {
        var path = Path.Combine(_directory, name);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>A clock whose local time zone is UTC, so file dates do not depend on the machine.</summary>
    private sealed class LocalTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
