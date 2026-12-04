using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.ComponentModel;
using Workspace.ViewModels.Submitted;

namespace Workspace.UI.Views;

/// <summary>Submitted cards open their document; scrolling near the end loads the next page.</summary>
public partial class SubmittedPanel : UserControl
{
    private SubmittedPanelViewModel? _model;
    private ScrollViewer? _scroll;

    public SubmittedPanel()
    {
        InitializeComponent();
        CardList.TemplateApplied += (_, _) => AttachScrollViewer();
        UserFilterBox.AddHandler(KeyDownEvent, OnUserFilterKeyDown, RoutingStrategies.Tunnel);
    }

    private void AttachScrollViewer()
    {
        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
        }

        _scroll = CardList.FindDescendantOfType<ScrollViewer>();
        if (_scroll is not null)
        {
            _scroll.ScrollChanged += OnScrollChanged;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
        }

        _model = DataContext as SubmittedPanelViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SubmittedPanelViewModel.SelectedCard) && _model?.SelectedCard is { } card)
        {
            CardList.ScrollIntoView(card);
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_model is not { CanLoadMore: true, IsLoading: false, IsLoadingMore: false } model || _scroll is null)
        {
            return;
        }

        const double LoadingDistance = 160;
        if (_scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - LoadingDistance)
        {
            _ = model.LoadMoreCommand.ExecuteAsync(null);
        }
    }

    private void OnUserFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is SubmittedPanelViewModel model)
        {
            _ = model.ApplyUserFilterCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }

    private void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (CardAt(e.Source) is { } card && !IsInsideButton(e.Source))
        {
            Model?.OpenCard(card, pin: false);
        }
    }

    private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (CardAt(e.Source) is { } card && !IsInsideButton(e.Source))
        {
            Model?.OpenCard(card, pin: true);
        }
    }

    private SubmittedPanelViewModel? Model => DataContext as SubmittedPanelViewModel;

    private static SubmittedCardViewModel? CardAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as SubmittedCardViewModel;

    private static bool IsInsideButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
