using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Diff;
using Workspace.Core.Extensions;
using Workspace.Core.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Util;

namespace Workspace.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>Registers Core services and options. Add new Core services here.</summary>
    public static IServiceCollection AddWorkspaceCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddOptions<P4Options>().BindConfiguration(P4Options.SectionName).PostConfigure(options => options.ApplySafetyLimits());
        services.AddOptions<ConnectionsState>().BindConfiguration(ConnectionsState.SectionName);
        services.AddOptions<UiState>().BindConfiguration(UiState.SectionName);
        services.AddOptions<PickerState>().BindConfiguration(PickerState.SectionName);
        // Needs AppPaths, which the host registers.
        services.AddSingleton<ISettingsWriter, JsonSettingsWriter>();
        // The session selects the file with CacheDatabase.UseConnection.
        services.AddSingleton<CacheDatabase>();
        services.AddSingleton<ICacheStore, SqliteCacheStore>();
        services.AddSingleton<SyncHistoryStore>();

        // The log panel's ring buffer; extension tools write their output to it too.
        services.AddSingleton<P4CommandLogSink>(sp => new P4CommandLogSink(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IP4CommandLog>(sp => sp.GetRequiredService<P4CommandLogSink>());
        // The only P4Runner (it owns the connection gate). Everything else takes IP4Runner, the login decorator,
        // whose ILoginPrompt the ViewModels layer registers.
        services.AddSingleton<P4Runner>();
        services.AddSingleton<IP4VersionProbe>(sp => sp.GetRequiredService<P4Runner>());
        services.AddSingleton<IP4Runner>(sp => new LoginRetryRunner(
            sp.GetRequiredService<P4Runner>(),
            sp.GetRequiredService<ILoginPrompt>(),
            sp.GetRequiredService<ILogger<LoginRetryRunner>>()));
        services.AddSingleton<IDiffService, DiffService>();
        services.AddSingleton<IOperationQueue, OperationQueue>();

        services.AddSingleton<IChangeNotifier, ChangeNotifier>();
        services.AddSingleton<IConnectionService, ConnectionService>();
        services.AddSingleton<IWorkspaceService, WorkspaceService>();
        services.AddSingleton<ILocalFileSystem, LocalFileSystem>();
        services.AddSingleton<IFileStatusService, FileStatusService>();
        services.AddSingleton<ILocalTreeService, LocalTreeService>();
        services.AddSingleton<IFileActionsService, FileActionsService>();
        services.AddSingleton<IReconcileService, ReconcileService>();
        services.AddSingleton<ExtensionLoader>();
        services.AddSingleton<ExtensionToolRunner>();
        // P4 Code Review is the only HTTP client; a short timeout keeps a dead server from stalling its menu.
        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(10) });
        services.AddSingleton<IHistoryService, HistoryService>();
        services.AddSingleton<IContentService, ContentService>();
        services.AddSingleton<IChangelistService, ChangelistService>();
        services.AddSingleton<IShelfMatchService, ShelfMatchService>();
        services.AddSingleton<ActionOverrideRegistry>();
        services.AddSingleton<IResolveService, ResolveService>();
        services.AddSingleton<ISyncService, SyncService>();
        services.AddSingleton<ICodeReviewService, CodeReviewService>();
        return services;
    }
}
