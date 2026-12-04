using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Settings;

/// <summary>Replaces one top-level section of <c>settings.json</c> atomically (temp file + move).</summary>
public sealed partial class JsonSettingsWriter(AppPaths paths, ILogger<JsonSettingsWriter> logger) : ISettingsWriter, IDisposable
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task UpdateSectionAsync<T>(string section, T value, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(section);
        ArgumentNullException.ThrowIfNull(typeInfo);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // File work off the caller's thread, which may be the UI thread.
            await Task.Run(() => Write(section, value, typeInfo), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private void Write<T>(string section, T value, JsonTypeInfo<T> typeInfo)
    {
        var path = paths.UserSettingsFile;
        if (!UserSettingsFile.TryRead(path, out var root))
        {
            // Rewriting would drop the other sections; keep the user's text in .bad instead.
            File.Move(path, path + UserSettingsFile.BadFileSuffix, overwrite: true);
            LogCorruptFileReplaced(logger, path);
        }

        root[section] = JsonSerializer.SerializeToNode(value, typeInfo);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            root.WriteTo(writer);
        }

        File.Move(temp, path, overwrite: true);
        LogSectionWritten(logger, section, path);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings file {Path} was not valid JSON; moved it to .bad and started a new one")]
    private static partial void LogCorruptFileReplaced(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Wrote settings section {Section} to {Path}")]
    private static partial void LogSectionWritten(ILogger logger, string section, string path);
}
