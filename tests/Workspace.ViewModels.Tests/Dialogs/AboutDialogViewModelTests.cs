using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Dialogs;

public sealed class AboutDialogViewModelTests
{
    private readonly FakePlatformService _platform = new();

    [Fact]
    public void OpenProject_OpensTheGitHubRepository()
    {
        var vm = new AboutDialogViewModel(_platform);

        vm.OpenProjectCommand.Execute(null);

        Assert.Equal([AboutDialogViewModel.ProjectUrl], _platform.OpenedUrls);
    }

    [Fact]
    public void OpenNotice_OpensItsUrl()
    {
        var vm = new AboutDialogViewModel(_platform);
        var notice = vm.Notices[0];

        vm.OpenNoticeCommand.Execute(notice);

        Assert.Equal([notice.Url], _platform.OpenedUrls);
    }
}
