namespace Workspace.Core.Settings;

/// <summary>A saved server connection. Settable properties so the configuration binder can fill it.</summary>
public sealed class ConnectionProfile
{
    public string Id { get; set; } = "";

    public string Port { get; set; } = "";

    public string User { get; set; } = "";

    public string? LastClient { get; set; }

    /// <summary>Null lets the connection decide (utf8 for unicode servers).</summary>
    public string? Charset { get; set; }
}
