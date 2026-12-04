using Workspace.Core.Backend;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Session;

/// <summary><see cref="ILoginPrompt"/> backed by the Login and Trust dialogs. Callable from any thread.</summary>
public sealed class DialogLoginPrompt(IDialogService dialogs, IUiDispatcher dispatcher) : ILoginPrompt
{
    public Task<string?> RequestPasswordAsync(P4Context ctx, string? error, CancellationToken ct) =>
        ShowOnUiThreadAsync(() => dialogs.ShowAsync<string>(new LoginDialogViewModel(ctx.User, ctx.Port, error)), ct);

    public Task<bool> ConfirmTrustAsync(P4Context ctx, string serverMessage, string? fingerprint, CancellationToken ct) =>
        ShowOnUiThreadAsync(() => dialogs.ShowAsync<bool>(new TrustDialogViewModel(ctx.Port, serverMessage, fingerprint)), ct);

    private Task<T> ShowOnUiThreadAsync<T>(Func<Task<T>> show, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.Post(() => _ = ShowAsync());
        return completion.Task.WaitAsync(ct);

        async Task ShowAsync()
        {
            try
            {
                completion.TrySetResult(await show());
            }
            catch (Exception e)
            {
                completion.TrySetException(e);
            }
        }
    }
}
