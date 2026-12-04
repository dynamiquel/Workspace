using Microsoft.Extensions.DependencyInjection;
using Workspace.Core.Backend;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Logging;
using Workspace.ViewModels.Operations;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.Submitted;
using Workspace.ViewModels.CodeReview;
using Workspace.ViewModels.Toasts;
using Workspace.ViewModels.TopBar;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels;

public static class ViewModelServiceCollectionExtensions
{
    /// <summary>Registers ViewModels. Shell-level ViewModels are singletons; documents and dialogs are transient.</summary>
    public static IServiceCollection AddWorkspaceViewModels(this IServiceCollection services)
    {
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<SessionViewModel>();

        // Shared by the shell and every panel that opens documents.
        services.AddSingleton<DocumentsViewModel>();
        services.AddSingleton<DocumentFactory>();
        services.AddSingleton<ToastsViewModel>();
        services.AddSingleton<IToastService>(sp => sp.GetRequiredService<ToastsViewModel>());
        services.AddSingleton<ILoginPrompt, DialogLoginPrompt>();

        services.AddSingleton<TopBarViewModel>();
        services.AddSingleton<ConnectionPickerViewModel>();
        services.AddSingleton<OperationsViewModel>();
        services.AddSingleton<LogViewModel>();
        services.AddSingleton<ToolMenuBuilder>();
        services.AddSingleton<ExplorerNavigationService>();
        services.AddSingleton<ChangelistActions>();
        services.AddSingleton<SyncActions>();
        services.AddSingleton<DepotTreeViewModel>();
        services.AddSingleton<WorkspaceTreeViewModel>();
        services.AddSingleton<ExplorerViewModel>();
        services.AddSingleton<PendingPanelViewModel>();
        services.AddSingleton<SubmittedPanelViewModel>();
        services.AddSingleton<CodeReviewActions>();

        services.AddTransient<StatusBarViewModel>();
        services.AddTransient<ConnectionDialogViewModel>();
        services.AddSingleton<Func<ConnectionDialogViewModel>>(sp => sp.GetRequiredService<ConnectionDialogViewModel>);
        services.AddTransient<ManageConnectionsDialogViewModel>();
        services.AddSingleton<Func<ManageConnectionsDialogViewModel>>(sp => sp.GetRequiredService<ManageConnectionsDialogViewModel>);
        services.AddTransient<SettingsDialogViewModel>();
        services.AddSingleton<Func<SettingsDialogViewModel>>(sp => sp.GetRequiredService<SettingsDialogViewModel>);
        services.AddTransient<KeyboardShortcutsDialogViewModel>();
        return services;
    }
}
