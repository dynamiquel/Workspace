namespace Workspace.ViewModels.Services;

/// <summary>Short notifications in the bottom-right corner. Safe to call from any thread.</summary>
public interface IToastService
{
    void Show(string message, ToastKind kind = ToastKind.Info);
}
