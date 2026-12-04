using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Extensions;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Extensions;

/// <summary>One colored description badge; a badge with a URL opens it in the browser.</summary>
public sealed class BadgeViewModel
{
    public BadgeViewModel(Badge badge, IPlatformService platform)
    {
        ArgumentNullException.ThrowIfNull(badge);
        ArgumentNullException.ThrowIfNull(platform);
        Text = badge.Text;
        Color = badge.Color;
        Url = badge.Url;
        HasUrl = !string.IsNullOrWhiteSpace(badge.Url);
        OpenCommand = HasUrl ? new AsyncRelayCommand(() =>
        {
            platform.OpenUrl(badge.Url!);
            return Task.CompletedTask;
        }) : null;
    }

    public string Text { get; }

    public string Color { get; }

    public string? Url { get; }

    public bool HasUrl { get; }

    public ICommand? OpenCommand { get; }
}
