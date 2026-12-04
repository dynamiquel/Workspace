namespace Workspace.ViewModels.Documents;

/// <summary>A tab in the document area. Implementations derive from <see cref="ViewModelBase"/>.</summary>
public interface IDocumentViewModel : IDisposable
{
    /// <summary>Identity, e.g. <c>file://demo/Dev/a.cpp</c>, <c>cl:123</c>, <c>diff:opened://demo/Dev/a.cpp</c>.</summary>
    string Key { get; }

    string Title { get; }

    string? ToolTip { get; }

    /// <summary>Preview tabs are replaced by the next single-click open. Raise PropertyChanged when it changes.</summary>
    bool IsPreview { get; set; }

    Task LoadAsync(CancellationToken ct);

    Task RefreshAsync(CancellationToken ct);
}
