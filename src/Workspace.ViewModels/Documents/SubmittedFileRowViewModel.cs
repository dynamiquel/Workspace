using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.ViewModels.Documents;

/// <summary>One file in a submitted CL document (read-only).</summary>
public sealed class SubmittedFileRowViewModel
{
    public SubmittedFileRowViewModel(SubmittedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = file;
        FileName = P4Path.Unescape(P4Path.FileName(file.DepotPath));
        FolderPath = P4Path.Parent(file.DepotPath);
    }

    public SubmittedFile File { get; }

    public string DepotPath => File.DepotPath;

    public string FileName { get; }

    public string FolderPath { get; }

    public string Action => File.Action;

    public int Rev => File.Rev;

    public string RevText => "#" + File.Rev.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool IsEdit => Action == "edit";

    public bool IsAdd => Action is "add" or "branch" or "integrate" or "move/add";

    public bool IsDelete => Action is "delete" or "move/delete";

    public bool IsMove => Action.StartsWith("move", StringComparison.Ordinal);
}
