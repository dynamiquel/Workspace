using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Diff;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.CodeReview;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Documents;

/// <summary>Builds documents with their services so panels do not need to know every document dependency.</summary>
public sealed class DocumentFactory(
    SessionViewModel session,
    IHistoryService history,
    IContentService content,
    IChangelistService changelists,
    IShelfMatchService shelfMatches,
    IResolveService resolve,
    IDiffService diff,
    IOperationQueue queue,
    DocumentsViewModel documents,
    IPlatformService platform,
    IToastService toasts,
    IDialogService dialogs,
    ChangelistActions changelistActions,
    ToolMenuBuilder tools,
    CodeReviewActions codeReview,
    ExplorerNavigationService navigation,
    IOptionsMonitor<UiState> uiState,
    IOptionsMonitor<P4Options> p4Options,
    ISettingsWriter settings,
    TimeProvider time,
    ILogger<FolderHistoryDocumentViewModel> folderLogger,
    ILogger<FileDocumentViewModel> fileLogger,
    ILogger<PendingChangelistDocumentViewModel> pendingLogger,
    ILogger<DiffDocumentViewModel> diffLogger,
    ILogger<SubmittedChangelistDocumentViewModel> submittedLogger,
    ILogger<MergeDocumentViewModel> mergeLogger)
{
    public FolderHistoryDocumentViewModel CreateFolderHistory(ExplorerNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return CreateFolderHistory(node.ClientPath, node.Name, node.DepotPath);
    }

    public FolderHistoryDocumentViewModel CreateFolderHistory(string clientDirPath, string title, string? depotDirPath) =>
        new(clientDirPath, title, depotDirPath, session, history, queue, documents, platform, toasts, this, folderLogger);

    public FileDocumentViewModel CreateFile(ExplorerNodeViewModel node, bool fromWorkspace)
    {
        ArgumentNullException.ThrowIfNull(node);
        return CreateFile(
            $"file:{node.DepotPath ?? node.ClientPath}",
            node.Name,
            node.ClientPath,
            node.DepotPath,
            node.LocalPath,
            node.State?.OpenType ?? node.State?.HeadType,
            fromWorkspace,
            node.State?.IsOpened == true ? node.State.OpenChange : null);
    }

    public FileDocumentViewModel CreateFile(
        string key, string fileName, string? clientPath, string? depotPath, string? localPath,
        string? serverType, bool fromWorkspace, int? openChange = null) =>
        new(key, fileName, clientPath, depotPath, localPath, serverType, fromWorkspace, openChange,
            session, history, content, queue, documents, platform, toasts, uiState, p4Options, settings, time,
            this, fileLogger);

    public PendingChangelistDocumentViewModel CreatePendingChangelist(PendingChangelist pending) =>
        new(pending, session, changelists, shelfMatches, queue, documents, this, platform, toasts,
            changelistActions, tools, codeReview, navigation, pendingLogger);

    public SubmittedChangelistDocumentViewModel CreateSubmittedChangelist(int change) =>
        new(change, changelists, queue, documents, this, platform, toasts, session, submittedLogger);

    /// <summary>Manual merge for an opened file.</summary>
    public MergeDocumentViewModel CreateMerge(ChangelistFileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(row.State);
        return new MergeDocumentViewModel(
            row.FileName, row.DepotPath, row.State.LocalPath, row.State.OpenType ?? row.State.HeadType,
            session, resolve, queue, documents, toasts, dialogs, p4Options, mergeLogger);
    }

    /// <summary>Revision vs its previous revision; adds have no left side and deletes have no right side.</summary>
    public DiffDocumentViewModel CreateSubmittedFileDiff(
        string depotPath, string fileName, int revision, string action, string? serverType)
    {
        var add = action is "add" or "branch" or "integrate" or "move/add";
        var delete = action is "delete" or "move/delete";
        var leftSpec = add || revision <= 1 ? null : $"{depotPath}#{revision - 1}";
        var rightSpec = delete ? null : $"{depotPath}#{revision}";
        return CreateDiff(
            $"diff:submitted:{depotPath}#{revision}",
            $"Diff: {fileName} #{revision}" + (delete ? "" : " vs #" + (revision - 1)),
            fileName,
            depotPath,
            localPath: null,
            leftSpec,
            rightSpec,
            rightIsWorking: false,
            change: null,
            fileIsOpened: false,
            serverType,
            add ? "Empty" : $"Revision #{revision - 1}",
            delete ? "Empty" : $"Revision #{revision}");
    }

    /// <summary>Have vs the working file for an opened file (adds start from an empty left side).</summary>
    public DiffDocumentViewModel CreateOpenedDiff(int change, ChangelistFileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row.State);
        var state = row.State;
        var leftSpec = state.OpenAction is "add" or "branch" or "integrate"
            ? null
            : state.MovedFrom is { } moved
                ? moved + "#have"
                : state.DepotPath + "#have";
        return CreateDiff(
            $"diff:opened:{state.DepotPath}",
            $"Diff: {row.FileName} vs have",
            row.FileName,
            state.DepotPath,
            state.LocalPath,
            leftSpec,
            rightSpec: null,
            rightIsWorking: true,
            state.OpenChange ?? change,
            fileIsOpened: true,
            state.OpenType ?? state.HeadType,
            "Have",
            "Working");
    }

    /// <summary>Have vs the shelved revision of a pending CL (read-only).</summary>
    public DiffDocumentViewModel CreateShelvedDiff(int change, ChangelistFileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row.ShelvedFile);
        var shelved = row.ShelvedFile;
        var leftSpec = shelved.Action is "add" or "branch" or "integrate"
            ? null
            : shelved.DepotPath + "#have";
        return CreateDiff(
            $"diff:shelved:{change}:{shelved.DepotPath}",
            $"Diff: {row.FileName} (shelved)",
            row.FileName,
            shelved.DepotPath,
            localPath: null,
            leftSpec,
            $"{shelved.DepotPath}@={change}",
            rightIsWorking: false,
            change: null,
            fileIsOpened: false,
            shelved.Type,
            "Have",
            $"Shelved @{change}");
    }

    /// <summary>Revision vs its previous revision (read-only, used by the file document and submitted files).</summary>
    public DiffDocumentViewModel CreateRevisionDiff(
        string depotPath, string fileName, int revision, string? serverType) =>
        CreateDiff(
            $"diff:previous:{depotPath}#{revision}",
            $"Diff: {fileName} #{revision} vs #{revision - 1}",
            fileName,
            depotPath,
            localPath: null,
            $"{depotPath}#{revision - 1}",
            $"{depotPath}#{revision}",
            rightIsWorking: false,
            change: null,
            fileIsOpened: false,
            serverType,
            $"Revision #{revision - 1}",
            $"Revision #{revision}");

    /// <summary>A depot revision vs the working file; writable only when the file is opened.</summary>
    public DiffDocumentViewModel CreateWorkspaceDiff(
        string depotPath, string fileName, int revision, string localPath, string? serverType, int? openChange) =>
        CreateDiff(
            $"diff:workspace:{depotPath}#{revision}",
            $"Diff: {fileName} vs workspace",
            fileName,
            depotPath,
            localPath,
            $"{depotPath}#{revision}",
            rightSpec: null,
            rightIsWorking: true,
            openChange,
            fileIsOpened: openChange is not null,
            serverType,
            $"Revision #{revision}",
            "Working");

    /// <summary>Diff Against Have from the explorer.</summary>
    public DiffDocumentViewModel CreateHaveDiff(ExplorerNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node.State);
        var state = node.State;
        return CreateDiff(
            $"diff:have:{state.DepotPath}",
            $"Diff: {node.Name} vs have",
            node.Name,
            state.DepotPath,
            state.LocalPath,
            state.DepotPath + "#have",
            rightSpec: null,
            rightIsWorking: true,
            state.OpenChange,
            fileIsOpened: state.IsOpened,
            state.OpenType ?? state.HeadType,
            "Have",
            "Working");
    }

    private DiffDocumentViewModel CreateDiff(
        string key, string title, string fileName, string? depotPath, string? localPath,
        string? leftSpec, string? rightSpec, bool rightIsWorking, int? change, bool fileIsOpened,
        string? serverType, string leftTitle, string rightTitle) =>
        new(key, title, fileName, depotPath, localPath, leftSpec, rightSpec, rightIsWorking, change, fileIsOpened,
            serverType, leftTitle, rightTitle, session, content, changelists, diff, queue, documents, platform,
            toasts, dialogs, p4Options, diffLogger);
}
