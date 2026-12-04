using Workspace.Core.Backend;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Session;

public sealed class DialogLoginPromptTests
{
    private static readonly P4Context Ctx = new("ssl:perforce:1666", "bob", null, null);

    [Fact]
    public async Task RequestPassword_ShowsLoginDialogWithPreviousError()
    {
        var dialogs = new ScriptedDialogService { Respond = _ => "secret" };
        var prompt = new DialogLoginPrompt(dialogs, new ImmediateDispatcher());

        var password = await prompt.RequestPasswordAsync(Ctx, "Password invalid.", TestContext.Current.CancellationToken);

        Assert.Equal("secret", password);
        var dialog = Assert.IsType<LoginDialogViewModel>(Assert.Single(dialogs.Shown));
        Assert.Equal("Password invalid.", dialog.Error);
        Assert.Contains("bob on ssl:perforce:1666", dialog.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmTrust_ShowsTrustDialog()
    {
        var dialogs = new ScriptedDialogService { Respond = _ => true };
        var prompt = new DialogLoginPrompt(dialogs, new ImmediateDispatcher());

        Assert.True(await prompt.ConfirmTrustAsync(Ctx, "WARNING P4PORT IDENTIFICATION HAS CHANGED!", "AA:BB", TestContext.Current.CancellationToken));

        var dialog = Assert.IsType<TrustDialogViewModel>(Assert.Single(dialogs.Shown));
        Assert.True(dialog.IsKeyChanged);
        Assert.Equal("AA:BB", dialog.Fingerprint);
    }
}
