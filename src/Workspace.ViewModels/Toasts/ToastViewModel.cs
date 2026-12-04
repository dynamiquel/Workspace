using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Toasts;

public sealed class ToastViewModel(string message, ToastKind kind) : ViewModelBase
{
    public string Message { get; } = message;

    public ToastKind Kind { get; } = kind;

    public bool IsInfo => Kind == ToastKind.Info;

    public bool IsSuccess => Kind == ToastKind.Success;

    public bool IsWarning => Kind == ToastKind.Warning;

    public bool IsError => Kind == ToastKind.Error;
}
