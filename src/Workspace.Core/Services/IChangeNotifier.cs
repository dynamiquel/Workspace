namespace Workspace.Core.Services;

public interface IChangeNotifier
{
    void Publish(ChangeScope scope);

    /// <summary>Raised on the publishing thread. Handlers debounce their refreshes.</summary>
    event EventHandler<ChangeScope>? Changed;
}
