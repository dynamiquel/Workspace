using System.Collections.Concurrent;
using System.Text.Json.Serialization.Metadata;
using Workspace.Core.Settings;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>Records each written section; <see cref="Written"/> fires after the write, so tests can update a monitor.</summary>
internal sealed class RecordingSettingsWriter : ISettingsWriter
{
    public ConcurrentQueue<(string Section, object? Value)> Writes { get; } = new();

    public event Action<string, object?>? Written;

    public IEnumerable<T> WritesOf<T>(string section) => Writes.Where(w => w.Section == section).Select(w => (T)w.Value!);

    public Task UpdateSectionAsync<T>(string section, T value, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        Writes.Enqueue((section, value));
        Written?.Invoke(section, value);
        return Task.CompletedTask;
    }
}
