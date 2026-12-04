using Workspace.ViewModels.Services;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Toasts;

namespace Workspace.ViewModels.Tests.Toasts;

public sealed class ToastsViewModelTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly ToastsViewModel _toasts;

    public ToastsViewModelTests()
    {
        _toasts = new ToastsViewModel(new ImmediateDispatcher(), _time);
    }

    [Fact]
    public void Show_MoreThanMax_KeepsNewest()
    {
        for (var i = 1; i <= 5; i++)
        {
            _toasts.Show($"toast {i}");
        }

        Assert.Equal(["toast 3", "toast 4", "toast 5"], _toasts.Items.Select(t => t.Message));
    }

    [Fact]
    public async Task Show_HidesAfterLifetime()
    {
        _toasts.Show("Submitted change 42", ToastKind.Success);
        _time.Advance(ToastsViewModel.Lifetime - TimeSpan.FromMilliseconds(100));
        Assert.Single(_toasts.Items);

        _time.Advance(TimeSpan.FromMilliseconds(200));

        await Wait.UntilAsync(() => _toasts.Items.Count == 0);
    }

    [Fact]
    public void Dismiss_RemovesToast()
    {
        _toasts.Show("one", ToastKind.Error);
        var toast = Assert.Single(_toasts.Items);
        Assert.True(toast.IsError);

        _toasts.DismissCommand.Execute(toast);

        Assert.Empty(_toasts.Items);
    }
}
