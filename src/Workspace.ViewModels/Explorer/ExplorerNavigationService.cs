namespace Workspace.ViewModels.Explorer;

/// <summary>
/// Lets documents ask the explorer to reveal a path without depending on <see cref="ExplorerViewModel"/> (which
/// owns documents through the factory). The explorer installs the handler when it is created.
/// </summary>
public sealed class ExplorerNavigationService
{
    internal Func<string, bool, Task>? Navigate { get; set; }

    /// <param name="depotMode">True selects the Depot tree; false the Workspace tree.</param>
    public Task RevealAsync(string clientPath, bool depotMode) =>
        Navigate?.Invoke(clientPath, depotMode) ?? Task.CompletedTask;
}
