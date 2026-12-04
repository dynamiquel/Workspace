namespace Workspace.ViewModels.Services;

/// <summary>Marshals work onto the UI thread without ViewModels depending on a UI framework.</summary>
public interface IUiDispatcher
{
    bool IsOnUiThread { get; }
    void Post(Action action);
    Task InvokeAsync(Action action);
}
