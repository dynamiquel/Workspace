using CommunityToolkit.Mvvm.Input;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Dialogs;

/// <summary>About page: project link, the MIT license and the third-party notices for shipped components.</summary>
public sealed partial class AboutDialogViewModel : DialogViewModel<bool>
{
    public const string ProjectUrl = "https://github.com/dynamiquel/Workspace";

    private const string MitLicense = """
        MIT License

        Copyright (c) 2026

        Permission is hereby granted, free of charge, to any person obtaining a copy
        of this software and associated documentation files (the "Software"), to deal
        in the Software without restriction, including without limitation the rights
        to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
        copies of the Software, and to permit persons to whom the Software is
        furnished to do so, subject to the following conditions:

        The above copyright notice and this permission notice shall be included in all
        copies or substantial portions of the Software.

        THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
        IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
        FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
        AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
        LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
        OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
        SOFTWARE.
        """;

    private readonly IPlatformService _platform;

    public AboutDialogViewModel(IPlatformService platform)
    {
        _platform = platform;
    }

    public override string Title => "About Workspace";

    public string Version => $"Version {typeof(AboutDialogViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"}";

    public string ProjectText => "dynamiquel/Workspace";

    public string MitLicenseText => MitLicense;

    public IReadOnlyList<LicenseNotice> Notices { get; } =
    [
        new("Avalonia", "MIT", "https://github.com/AvaloniaUI/Avalonia"),
        new("AvaloniaEdit", "MIT", "https://github.com/AvaloniaUI/AvaloniaEdit"),
        new("Semi.Avalonia", "MIT", "https://github.com/irihitech/Semi.Avalonia"),
        new("CommunityToolkit.Mvvm", "MIT", "https://github.com/CommunityToolkit/dotnet"),
        new("DiffPlex", "Apache-2.0", "https://github.com/mmanela/diffplex"),
        new("Microsoft.Data.Sqlite", "MIT", "https://github.com/dotnet/efcore"),
        new("Microsoft.Extensions", "MIT", "https://github.com/dotnet/runtime"),
        new("TextMateSharp / TextMate grammars", "MIT", "https://github.com/danipen/TextMateSharp"),
        new("Google Sans", "SIL Open Font License 1.1", "https://github.com/googlefonts/googlesans"),
        new("JetBrains Mono", "SIL Open Font License 1.1", "https://github.com/JetBrains/JetBrainsMono"),
        new("Codicons", "CC BY 4.0", "https://github.com/microsoft/vscode-codicons"),
        new(".NET", "MIT", "https://github.com/dotnet/runtime"),
    ];

    [RelayCommand]
    private void OpenProject() => _platform.OpenUrl(ProjectUrl);

    [RelayCommand]
    private void OpenNotice(LicenseNotice? notice)
    {
        if (notice is not null)
        {
            _platform.OpenUrl(notice.Url);
        }
    }

    [RelayCommand]
    private void CloseDialog() => Close(true);
}
