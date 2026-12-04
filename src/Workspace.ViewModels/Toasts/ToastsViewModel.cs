using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Toasts;

/// <summary>The toast overlay (bottom right): at most <see cref="MaxVisible"/>, each hidden after <see cref="Lifetime"/>.</summary>
public sealed partial class ToastsViewModel(IUiDispatcher dispatcher, TimeProvider time) : ViewModelBase, IToastService
{
    public const int MaxVisible = 3;
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(3);

    /// <summary>Oldest first. Changed on the UI thread only.</summary>
    public ObservableCollection<ToastViewModel> Items { get; } = [];

    public void Show(string message, ToastKind kind = ToastKind.Info)
    {
        ArgumentNullException.ThrowIfNull(message);
        var toast = new ToastViewModel(message, kind);
        dispatcher.Post(() =>
        {
            while (Items.Count >= MaxVisible)
            {
                Items.RemoveAt(0);
            }

            Items.Add(toast);
        });
        _ = HideLaterAsync(toast);
    }

    [RelayCommand]
    private void Dismiss(ToastViewModel toast) => Items.Remove(toast);

    private async Task HideLaterAsync(ToastViewModel toast)
    {
        await Task.Delay(Lifetime, time);
        dispatcher.Post(() => Items.Remove(toast));
    }
}
