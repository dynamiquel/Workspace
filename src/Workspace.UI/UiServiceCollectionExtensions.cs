using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Workspace.Core.Settings;
using Workspace.UI.Services;
using Workspace.UI.Views;
using Workspace.UI.Views.Dialogs;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.Submitted;
using Workspace.ViewModels.TopBar;

namespace Workspace.UI;

public static class UiServiceCollectionExtensions
{
    /// <summary>Registers UI services, options and ViewModel-to-View mappings.</summary>
    public static IServiceCollection AddWorkspaceUi(this IServiceCollection services)
    {
        services.AddOptions<UiOptions>().BindConfiguration(UiOptions.SectionName);

        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<IDialogService, AvaloniaDialogService>();
        services.AddSingleton<IPlatformService, AvaloniaPlatformService>();
        services.AddSingleton<ViewLocator>();

        // Map each ViewModel shown through a ContentControl/ItemsControl to its View here:
        services.AddView<ExplorerViewModel, ExplorerPanel>();
        services.AddView<PendingPanelViewModel, PendingPanel>();
        services.AddView<SubmittedPanelViewModel, SubmittedPanel>();
        services.AddView<FolderHistoryDocumentViewModel, FolderHistoryDocumentView>();
        services.AddView<FileDocumentViewModel, FileDocumentView>();
        services.AddView<PendingChangelistDocumentViewModel, PendingChangelistDocument>();
        services.AddView<SubmittedChangelistDocumentViewModel, SubmittedChangelistDocumentView>();
        services.AddView<MergeDocumentViewModel, MergeDocumentView>();
        services.AddView<DiffDocumentViewModel, DiffDocumentView>();
        services.AddView<MessageDialogViewModel, MessageDialogView>();
        services.AddView<PromptDialogViewModel, PromptDialogView>();
        services.AddView<EditDescriptionDialogViewModel, EditDescriptionDialogView>();
        services.AddView<SubmitDialogViewModel, SubmitDialogView>();
        services.AddView<LoginDialogViewModel, LoginDialogView>();
        services.AddView<TrustDialogViewModel, TrustDialogView>();
        services.AddView<ConnectionDialogViewModel, ConnectionDialogView>();
        services.AddView<ManageConnectionsDialogViewModel, ManageConnectionsDialogView>();
        services.AddView<ChangelistPickerDialogViewModel, ChangelistPickerDialogView>();
        services.AddView<MoveFileDialogViewModel, MoveFileDialogView>();
        services.AddView<GetRevisionDialogViewModel, GetRevisionDialogView>();
        services.AddView<FindChangelistDialogViewModel, FindChangelistDialogView>();
        services.AddView<ReconcilePreviewDialogViewModel, ReconcilePreviewDialogView>();
        services.AddView<SettingsDialogViewModel, SettingsDialogView>();
        services.AddView<KeyboardShortcutsDialogViewModel, KeyboardShortcutsDialogView>();
        services.AddView<AboutDialogViewModel, AboutDialogView>();

        return services;
    }

    /// <summary>Maps <typeparamref name="TViewModel"/> to <typeparamref name="TView"/> for the ViewLocator.</summary>
    public static IServiceCollection AddView<TViewModel, TView>(this IServiceCollection services)
        where TView : Control, new()
    {
        return services.AddSingleton(new ViewRegistration(typeof(TViewModel), static () => new TView()));
    }
}
