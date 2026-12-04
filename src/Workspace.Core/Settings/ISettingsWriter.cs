using System.Text.Json.Serialization.Metadata;

namespace Workspace.Core.Settings;

/// <summary>
/// Writes one section of the user <c>settings.json</c>. Readers keep using <c>IOptionsMonitor&lt;T&gt;</c>; the
/// file's reload-on-change source updates them, so there is no in-memory copy to keep in sync.
/// </summary>
public interface ISettingsWriter
{
    /// <param name="typeInfo">From <see cref="CoreJsonContext"/>, e.g. <c>CoreJsonContext.Default.UiState</c>.</param>
    Task UpdateSectionAsync<T>(string section, T value, JsonTypeInfo<T> typeInfo, CancellationToken ct);
}
