using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Asks before trusting an SSL server's key (<c>p4 trust</c>). Result is true to trust.</summary>
public sealed partial class TrustDialogViewModel(string port, string serverMessage, string? fingerprint) : DialogViewModel<bool>
{
    public override string Title => "Trust this server?";

    public string Port { get; } = port;

    public string Fingerprint { get; } = fingerprint ?? "(not reported)";

    /// <summary>The server's own wording; it says whether the key is new or has changed.</summary>
    public string ServerMessage { get; } = serverMessage;

    /// <summary>A known server now presents a different key: possibly an attack.</summary>
    public bool IsKeyChanged { get; } = serverMessage.Contains("IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase)
                                        || serverMessage.Contains("mismatch", StringComparison.OrdinalIgnoreCase);

    public string TrustText => IsKeyChanged ? "Replace and trust" : "Trust";

    [RelayCommand]
    private void Trust() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);
}
