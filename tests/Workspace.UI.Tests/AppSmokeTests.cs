using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Models;
using Workspace.Core.Settings;
using Workspace.UI.Themes;
using Workspace.UI.Views;
using Workspace.UI.Views.Dialogs;
using Workspace.ViewModels;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.TopBar;

namespace Workspace.UI.Tests;

public sealed class AppSmokeTests
{
    private static readonly string[] ThemeKeys =
    [
        "SemiColorBackground0", "SemiColorText0", "SemiColorPrimary",
        "Workspace.Surface.Window", "Workspace.Surface.ActivityBar", "Workspace.Surface.SideBar",
        "Workspace.Surface.Editor", "Workspace.Surface.StatusBar", "Workspace.Accent",
        "Workspace.Action.Edit", "Workspace.Action.Add", "Workspace.Action.Delete", "Workspace.Action.Move",
        "Workspace.Status.Outdated", "Workspace.Status.NeedsResolve", "Workspace.Status.Locked",
        "Workspace.Diff.Inserted", "Workspace.Diff.Deleted", "Workspace.Diff.Filler",
    ];

    [AvaloniaTheory]
    [InlineData("Google Sans")]
    [InlineData("JetBrains Mono")]
    [InlineData("codicon")]
    public void EmbeddedFont_Resolves(string family)
    {
        var typeface = new Typeface(new FontFamily($"avares://Workspace.UI/Assets/Fonts#{family}"));

        Assert.True(FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs));
        Assert.Equal(family, glyphs.FamilyName);
    }

    [AvaloniaFact]
    public void ThemeResources_ResolveInDarkAndLight()
    {
        var app = Application.Current!;
        foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            foreach (var key in ThemeKeys)
            {
                Assert.True(app.TryGetResource(key, variant, out var value), $"{key} missing for {variant}");
                Assert.IsType<ISolidColorBrush>(value, exactMatch: false);
            }
        }
    }

    [AvaloniaFact]
    public void MainWindow_RendersWithViewModelFromHost()
    {
        var services = ((App)Application.Current!).Services;
        var window = new MainWindow { DataContext = services.GetRequiredService<ShellViewModel>() };

        window.Show();

        Assert.Equal("Workspace", window.Title);
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }

    [AvaloniaFact]
    public void Codicons_EveryConstantHasAGlyph()
    {
        var typeface = new Typeface(new FontFamily("avares://Workspace.UI/Assets/Fonts#codicon"));
        Assert.True(FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs));
        var constants = typeof(Codicons).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).ToList();

        Assert.NotEmpty(constants);
        foreach (var field in constants)
        {
            var text = (string)field.GetRawConstantValue()!;
            Assert.True(glyphs.CharacterToGlyphMap.TryGetGlyph(text[0], out var glyph) && glyph != 0, $"Codicons.{field.Name} has no glyph");
        }
    }

    public static TheoryData<string> DialogNames =>
        ["message", "error", "prompt", "login", "trust", "trustChanged", "connection", "manageConnections",
         "changelist", "move", "revision", "reconcile", "settings", "shortcuts", "about", "submit",
         "editDescription", "findChangelist"];

    [AvaloniaTheory]
    [MemberData(nameof(DialogNames))]
    public void Dialogs_RenderTheirRegisteredView(string name)
    {
        var services = ((App)Application.Current!).Services;
        IDialogViewModel dialog = name switch
        {
            "message" => new MessageDialogViewModel("Revert files", "Revert 3 files? Local changes are lost.", "Revert", destructive: true),
            "error" => new MessageDialogViewModel("Submit failed", "Files are out of date.", cancelText: null, isError: true),
            "prompt" => new PromptDialogViewModel("New changelist", "Description", "Fix the build"),
            "login" => new LoginDialogViewModel("bob", "ssl:perforce:1666", "Password invalid."),
            "trust" => new TrustDialogViewModel("ssl:perforce:1666", "The fingerprint of the server is not known.", "AA:BB:CC"),
            "trustChanged" => new TrustDialogViewModel("ssl:perforce:1666", "WARNING P4PORT IDENTIFICATION HAS CHANGED!", "AA:BB:CC"),
            "manageConnections" => services.GetRequiredService<ManageConnectionsDialogViewModel>(),
            "changelist" => new ChangelistPickerDialogViewModel("Select changelist",
                [new ChangelistSummary(42, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Fix the build", ChangelistStatus.Pending, true)],
                allowNew: true),
            "move" => new MoveFileDialogViewModel("a.cpp", "//bob-dev/Source/a.cpp"),
            "revision" => new GetRevisionDialogViewModel("a.cpp", 3),
            "reconcile" => new ReconcilePreviewDialogViewModel("Source",
                [new ReconcileEntry("//d/Source/a.cpp", "//bob-dev/Source/a.cpp", "/ws/a.cpp", "edit", "text", 1)]),
            "settings" => services.GetRequiredService<SettingsDialogViewModel>(),
            "shortcuts" => services.GetRequiredService<KeyboardShortcutsDialogViewModel>(),
            "about" => new AboutDialogViewModel(services.GetRequiredService<IPlatformService>()),
            "submit" => new SubmitDialogViewModel("9", "Fix the build", [new SubmitFileRow("//demo/Dev/Source/A.cpp", "edit", false)]),
            "editDescription" => new EditDescriptionDialogViewModel(9, "Pending work"),
            "findChangelist" => new FindChangelistDialogViewModel(),
            _ => services.GetRequiredService<ConnectionDialogViewModel>(),
        };
        var window = new DialogWindow(dialog);

        window.Show();

        Assert.Equal(dialog.Title, window.Title);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("No view registered", StringComparison.Ordinal) == true);
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }

    [AvaloniaFact]
    public void Startup_CorruptSettingsFile_BackedUpAndDefaultsApply()
    {
        var services = ((App)Application.Current!).Services;
        var paths = services.GetRequiredService<AppPaths>();

        Assert.Equal(TestApp.CorruptSettings, File.ReadAllText(paths.UserSettingsFile + UserSettingsFile.BadFileSuffix));
        Assert.Equal(AppTheme.Dark, services.GetRequiredService<IOptionsMonitor<UiOptions>>().CurrentValue.Theme);
        Assert.Equal(30, services.GetRequiredService<IOptionsMonitor<P4Options>>().CurrentValue.PendingRefreshSeconds);
        Assert.IsType<JsonSettingsWriter>(services.GetRequiredService<ISettingsWriter>());
    }

    [AvaloniaFact]
    public void ViewLocator_BuildsRegisteredViewAndExplainsMissingOne()
    {
        var locator = new ViewLocator([new ViewRegistration(typeof(SampleViewModel), () => new Border())]);

        Assert.True(locator.Match(new SampleViewModel()));
        Assert.IsType<Border>(locator.Build(new SampleViewModel()));
        var fallback = Assert.IsType<TextBlock>(locator.Build(new UnregisteredViewModel()));
        Assert.Contains(nameof(UnregisteredViewModel), fallback.Text, StringComparison.Ordinal);
    }

    private sealed class SampleViewModel : ViewModelBase;

    private sealed class UnregisteredViewModel : ViewModelBase;
}
