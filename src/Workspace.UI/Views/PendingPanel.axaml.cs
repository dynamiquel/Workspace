using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workspace.UI.Views.Controls;
using Workspace.ViewModels.Pending;

namespace Workspace.UI.Views;

/// <summary>Card clicks open the CL document; dropped depot paths move files into the card's changelist.</summary>
public partial class PendingPanel : UserControl
{
    private PendingPanelViewModel? _model;

    public PendingPanel()
    {
        InitializeComponent();
        CardList.AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
        }

        _model = DataContext as PendingPanelViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PendingPanelViewModel.SelectedCard) && _model?.SelectedCard is { } card)
        {
            // The document can open before the card list has measured; scrolling after layout makes it visible.
            Dispatcher.UIThread.Post(() => CardList.ScrollIntoView(card));
        }
    }

    private void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (CardAt(e.Source) is not { } card || IsInsideButton(e.Source))
        {
            return;
        }

        Model?.OpenCard(card, pin: false);
    }

    private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (CardAt(e.Source) is { } card && !IsInsideButton(e.Source))
        {
            Model?.OpenCard(card, pin: true);
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (CardAt(e.Source) is not { } card || Model is not { } model)
        {
            return;
        }

        model.SelectedCard = card;
        if (model.BuildCardMenu(card) is not { Count: > 0 } items)
        {
            return;
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Classes.Add("bound");
        menu.Open(CardList);
        e.Handled = true;
    }

    private void OnCardDragOver(object? sender, DragEventArgs e)    {
        if (e.DataTransfer.Formats.Contains(ChangelistDragDrop.Format))
        {
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void OnCardDrop(object? sender, DragEventArgs e)
    {
        if (CardAt(e.Source) is not { } card)
        {
            return;
        }

        var paths = ChangelistDragDrop.Read(e.DataTransfer);
        if (paths.Count == 0)
        {
            return;
        }

        e.Handled = true;
        _ = Model?.MoveFilesAsync(card, paths);
    }

    private PendingPanelViewModel? Model => DataContext as PendingPanelViewModel;

    private static ChangelistCardViewModel? CardAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ChangelistCardViewModel;

    private static bool IsInsideButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
