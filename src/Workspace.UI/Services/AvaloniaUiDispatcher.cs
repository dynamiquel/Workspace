using Avalonia.Threading;
using Workspace.ViewModels.Services;

namespace Workspace.UI.Services;

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool IsOnUiThread => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public async Task InvokeAsync(Action action) => await Dispatcher.UIThread.InvokeAsync(action);
}
