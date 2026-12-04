using Workspace.ViewModels.Documents;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>A document whose load runs until cancelled, so tests can see the tab's lifetime token.</summary>
internal sealed class FakeDocument(string key) : ViewModelBase, IDocumentViewModel
{
    private bool _isPreview;

    public string Key { get; } = key;

    public string Title => Key;

    public string? ToolTip => null;

    public bool IsPreview
    {
        get => _isPreview;
        set => SetProperty(ref _isPreview, value);
    }

    public CancellationToken LoadToken { get; private set; }

    public int Loads { get; private set; }

    public int Refreshes { get; private set; }

    public bool IsDisposed { get; private set; }

    public async Task LoadAsync(CancellationToken ct)
    {
        Loads++;
        LoadToken = ct;
        await Task.Delay(Timeout.Infinite, ct);
    }

    public Task RefreshAsync(CancellationToken ct)
    {
        Refreshes++;
        return Task.CompletedTask;
    }

    public void Dispose() => IsDisposed = true;
}
