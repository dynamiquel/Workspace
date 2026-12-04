using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>Runs posted work inline, as if every caller were already on the UI thread.</summary>
internal sealed class ImmediateDispatcher : IUiDispatcher
{
    public bool IsOnUiThread => true;

    public void Post(Action action) => action();

    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}
