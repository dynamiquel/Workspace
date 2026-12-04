using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Extensions;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Extensions;

/// <summary>
/// Loaded extensions and the menu items they contribute to a context. A tool that cannot run
/// for the selection stays visible, disabled, with the reason as its tooltip. UI-thread only.
/// </summary>
public sealed partial class ToolMenuBuilder(
    ExtensionLoader loader,
    ExtensionToolRunner runner,
    SessionViewModel session,
    IOperationQueue queue,
    IToastService toasts,
    IPlatformService platform,
    ActionOverrideRegistry overrides,
    ILogger<ToolMenuBuilder> logger)
{
    public IReadOnlyList<ExtensionManifest> Extensions { get; private set; } = [];

    public string ExtensionsDirectory => loader.ExtensionsDirectory;

    /// <summary>After <see cref="LoadAsync"/> replaced <see cref="Extensions"/>; menus rebuild.</summary>
    public event EventHandler? ExtensionsChanged;

    /// <summary>A tool with <c>showOutput</c> started; the shell shows the log panel.</summary>
    public event EventHandler? OutputRequested;

    /// <summary>(Re)reads the extensions folder and the P4V tools file off the UI thread; problems become a toast.</summary>
    public async Task LoadAsync()
    {
        ExtensionLoadResult result;
        try
        {
            result = await queue.RunAsync("Loading extensions", OperationLane.Background, _ => Task.FromResult(loader.Load()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.LoadFailed(logger, e);
            toasts.Show($"Could not read the extensions folder: {e.Message}", ToastKind.Error);
            return;
        }

        Extensions = result.Extensions;
        overrides.Update(Extensions);
        if (result.Problems.Count == 1)
        {
            toasts.Show($"Skipped an extension: {result.Problems[0]}", ToastKind.Warning);
        }
        else if (result.Problems.Count > 1)
        {
            toasts.Show($"Skipped {result.Problems.Count} extensions; see the application log.", ToastKind.Warning);
        }

        foreach (var problem in result.Problems)
        {
            Log.Problem(logger, problem);
        }

        ExtensionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The session's connection plus a selection; null when not connected.</summary>
    public ToolSelection? CreateSelection(int? changelist = null, IReadOnlyList<string>? depotPaths = null,
                                          IReadOnlyList<string>? localPaths = null)    {
        if (session.Context is not { } ctx)
        {
            return null;
        }

        return new ToolSelection(ctx.Port, ctx.User)
        {
            Client = ctx.Client,
            Stream = session.Client?.Stream,
            Root = session.Client?.Root,
            Charset = ctx.Charset,
            Changelist = changelist,
            DepotPaths = depotPaths ?? [],
            LocalPaths = localPaths ?? [],
        };
    }

    /// <summary>One caption per extension, then its tools for <paramref name="context"/>; separators between extensions.</summary>
    public IReadOnlyList<MenuItemViewModel> Build(ToolMenuContext context, ToolSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var items = new List<MenuItemViewModel>();
        foreach (var extension in Extensions)
        {
            if (!extension.AppliesTo(selection.Port, selection.User))
            {
                continue;
            }

            var tools = extension.Tools.Where(t => t.Contexts.Contains(context)).ToList();
            if (tools.Count == 0)
            {
                continue;
            }

            if (items.Count > 0)
            {
                items.Add(MenuItemViewModel.Separator());
            }

            items.Add(MenuItemViewModel.Caption(extension.Name));
            foreach (var tool in tools)
            {
                var expansion = ToolArgumentExpander.Expand(tool, selection);
                var command = new AsyncRelayCommand(() => RunAsync(extension, tool, selection));
                items.Add(new MenuItemViewModel(tool.Label, command,
                                                expansion.IsEnabled ? expansion.CommandLine : expansion.DisabledReason,
                                                expansion.IsEnabled));
            }
        }

        return items;
    }

    /// <summary>
    /// The same tools grouped under one submenu per extension. The top bar uses this so a long tool list stays a
    /// tree instead of filling the whole dropdown.
    /// </summary>
    public IReadOnlyList<MenuItemViewModel> BuildTree(ToolMenuContext context, ToolSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var groups = new List<MenuItemViewModel>();
        foreach (var extension in Extensions)
        {
            if (!extension.AppliesTo(selection.Port, selection.User))
            {
                continue;
            }

            var tools = extension.Tools.Where(tool => tool.Contexts.Contains(context)).ToList();
            if (tools.Count == 0)
            {
                continue;
            }

            var tree = new ToolTree(extension.Name);
            foreach (var tool in tools)
            {
                var expansion = ToolArgumentExpander.Expand(tool, selection);
                var command = new AsyncRelayCommand(() => RunAsync(extension, tool, selection));
                tree.Add(tool.MenuPath, new MenuItemViewModel(
                    tool.Label, command,
                    expansion.IsEnabled ? expansion.CommandLine : expansion.DisabledReason,
                    expansion.IsEnabled));
            }

            groups.Add(tree.ToMenuItem());
        }

        return groups;
    }

    /// <summary>Badges from the loaded extensions for a changelist description.</summary>
    public IReadOnlyList<BadgeViewModel> CreateBadges(string? description)
    {
        if (session.Context is not { } ctx || string.IsNullOrEmpty(description))
        {
            return [];
        }

        return [.. BadgeMatcher.Compute(Extensions, ctx.Port, ctx.User, description)
            .Select(badge => new BadgeViewModel(badge, platform))];
    }

    /// <summary>Runs one tool for an action override or a caller that has already resolved the selection.</summary>
    public async Task RunAsync(ExtensionManifest extension, ExtensionTool tool, ToolSelection selection)
    {
        if (tool.ShowOutput)
        {
            OutputRequested?.Invoke(this, EventArgs.Empty);
        }

        try
        {
            var exitCode = await runner.RunAsync(extension, tool, selection);
            if (exitCode != 0)
            {
                toasts.Show($"{tool.Label} exited with code {exitCode}; its output is in the log panel.", ToastKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException e)
        {
            Log.RunFailed(logger, tool.Label, e);
            toasts.Show(e.Message, ToastKind.Error);
        }
    }

    /// <summary>Builds the extension's menu tree; P4V folders and manifest menuPath entries become submenus.</summary>
    private sealed class ToolTree(string header)
    {
        private readonly ToolNode _root = new(header, null);

        public void Add(IReadOnlyList<string> menuPath, MenuItemViewModel item)
        {
            var parent = _root;
            foreach (var group in menuPath.Where(group => !string.IsNullOrWhiteSpace(group)))
            {
                var existing = parent.Children.FirstOrDefault(child => child.Item is null
                                                                       && string.Equals(child.Header, group, StringComparison.Ordinal));
                if (existing is null)
                {
                    existing = new ToolNode(group, null);
                    parent.Children.Add(existing);
                }

                parent = existing;
            }

            parent.Children.Add(new ToolNode(item.Header, item));
        }

        public MenuItemViewModel ToMenuItem() => _root.ToMenuItem();

        private sealed class ToolNode(string header, MenuItemViewModel? item)
        {
            public string Header { get; } = header;

            public MenuItemViewModel? Item { get; } = item;

            public List<ToolNode> Children { get; } = [];

            public MenuItemViewModel ToMenuItem() => Item ?? new MenuItemViewModel(
                Header, children: [.. Children.Select(child => child.ToMenuItem())]);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load extensions")]
        public static partial void LoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Extension skipped: {Problem}")]
        public static partial void Problem(ILogger logger, string problem);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tool {Label} failed")]
        public static partial void RunFailed(ILogger logger, string label, Exception exception);
    }
}
