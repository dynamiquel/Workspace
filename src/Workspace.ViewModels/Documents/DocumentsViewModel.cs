using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// The document tabs. A single-click open replaces the preview tab; a pinned open, a double-click or
/// interaction pins it. Opening a <see cref="IDocumentViewModel.Key"/> that is already open activates that tab.
/// Closing cancels the tab's load and disposes it.
/// </summary>
public sealed partial class DocumentsViewModel : ViewModelBase, IDisposable
{
    private readonly ILogger<DocumentsViewModel> _logger;
    private readonly Dictionary<IDocumentViewModel, CancellationTokenSource> _lifetimes = new(ReferenceEqualityComparer.Instance);

    public DocumentsViewModel(ILogger<DocumentsViewModel> logger)
    {
        _logger = logger;
        Documents.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasDocuments));
    }

    /// <summary>Tab order.</summary>
    public ObservableCollection<IDocumentViewModel> Documents { get; } = [];

    [ObservableProperty]
    public partial IDocumentViewModel? Active { get; set; }

    public bool HasDocuments => Documents.Count > 0;

    public IDocumentViewModel? Preview => Documents.FirstOrDefault(d => d.IsPreview);

    /// <summary>Shows <paramref name="document"/> and starts loading it.</summary>
    /// <returns>The tab now active: <paramref name="document"/>, or the already open one with the same key (the duplicate is disposed).</returns>
    public IDocumentViewModel Open(IDocumentViewModel document, bool pin)
    {
        ArgumentNullException.ThrowIfNull(document);
        var existing = Documents.FirstOrDefault(d => d.Key == document.Key);
        if (existing is not null)
        {
            if (!ReferenceEquals(existing, document))
            {
                DisposeQuietly(document);
            }

            if (pin)
            {
                existing.IsPreview = false;
            }

            Active = existing;
            return existing;
        }

        document.IsPreview = !pin;
        var preview = pin ? null : Preview;
        if (preview is not null)
        {
            Documents[Documents.IndexOf(preview)] = document;
            Release(preview);
        }
        else
        {
            var index = Active is null ? Documents.Count : Documents.IndexOf(Active) + 1;
            Documents.Insert(index, document);
        }

        Active = document;
        var lifetime = new CancellationTokenSource();
        _lifetimes[document] = lifetime;
        _ = RunQuietlyAsync(document, document.LoadAsync, lifetime.Token);
        return document;
    }

    /// <summary>Refreshes the active tab (F5).</summary>
    public Task RefreshActiveAsync() =>
        Active is { } active && _lifetimes.TryGetValue(active, out var lifetime)
            ? RunQuietlyAsync(active, active.RefreshAsync, lifetime.Token)
            : Task.CompletedTask;

    [RelayCommand]
    public void Pin(IDocumentViewModel? document)
    {
        if (document is not null)
        {
            document.IsPreview = false;
        }
    }

    [RelayCommand]
    public void Close(IDocumentViewModel? document)
    {
        if (document is null)
        {
            return;
        }

        if (document is IUnsavedChangesDocument { HasUnsavedChanges: true } guarded)
        {
            _ = CloseAfterConfirmAsync(document, guarded);
            return;
        }

        CloseCore(document);
    }

    private async Task CloseAfterConfirmAsync(IDocumentViewModel document, IUnsavedChangesDocument guarded)
    {
        try
        {
            if (await guarded.ConfirmCloseAsync())
            {
                CloseCore(document);
            }
        }
        catch (Exception e)
        {
            LogDocumentFailed(_logger, document.Key, e);
        }
    }

    private void CloseCore(IDocumentViewModel document)
    {
        var index = Documents.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        var wasActive = ReferenceEquals(Active, document);
        Documents.RemoveAt(index);
        Release(document);
        if (wasActive)
        {
            Active = Documents.Count == 0 ? null : Documents[Math.Min(index, Documents.Count - 1)];
        }
    }

    [RelayCommand]
    public void CloseActive() => Close(Active);

    /// <summary>Closes every tab (context menu: Close All Tabs).</summary>
    public void CloseAll()
    {
        foreach (var document in Documents.ToList())
        {
            Close(document);
        }
    }

    /// <summary>Closes every tab except <paramref name="document"/>.</summary>
    public void CloseOthers(IDocumentViewModel? document)
    {
        if (document is null)
        {
            return;
        }

        foreach (var other in Documents.Where(candidate => !ReferenceEquals(candidate, document)).ToList())
        {
            Close(other);
        }
    }

    /// <summary>Closes the tabs before <paramref name="document"/>.</summary>
    public void CloseToLeft(IDocumentViewModel? document)
    {
        if (document is null)
        {
            return;
        }

        var index = Documents.IndexOf(document);
        for (var i = index - 1; i >= 0; i--)
        {
            Close(Documents[i]);
        }
    }

    /// <summary>Closes the tabs after <paramref name="document"/>.</summary>
    public void CloseToRight(IDocumentViewModel? document)
    {
        if (document is null)
        {
            return;
        }

        var index = Documents.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        for (var i = Documents.Count - 1; i > index; i--)
        {
            Close(Documents[i]);
        }
    }

    public void Dispose()
    {
        foreach (var document in Documents.ToList())
        {
            Release(document);
        }

        Documents.Clear();
        Active = null;
    }

    private void Release(IDocumentViewModel document)
    {
        if (_lifetimes.Remove(document, out var lifetime))
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }

        DisposeQuietly(document);
    }

    private async Task RunQuietlyAsync(IDocumentViewModel document, Func<CancellationToken, Task> action, CancellationToken ct)
    {
        try
        {
            await action(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // Documents show their own load errors; this only keeps a buggy one from going unobserved.
            LogDocumentFailed(_logger, document.Key, e);
        }
    }

    private void DisposeQuietly(IDocumentViewModel document)
    {
        try
        {
            document.Dispose();
        }
        catch (Exception e)
        {
            LogDocumentFailed(_logger, document.Key, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document {Key} failed")]
    private static partial void LogDocumentFailed(ILogger logger, string key, Exception exception);
}
