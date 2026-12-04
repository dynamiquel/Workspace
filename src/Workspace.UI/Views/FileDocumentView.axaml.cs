using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views;

/// <summary>
/// Applies and records the persisted history/code split. Grid row definitions are not bindable, so
/// the ratio moves between the ViewModel and the rows here.
/// </summary>
public partial class FileDocumentView : UserControl
{
    private const double MinRatio = 0.15;
    private const double MaxRatio = 0.85;

    private FileDocumentViewModel? _model;
    private bool _applyingRatio;

    public FileDocumentView()
    {
        InitializeComponent();
        HistoryPane.SizeChanged += OnPaneSizeChanged;
        CodePane.SizeChanged += OnPaneSizeChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
        }

        _model = DataContext as FileDocumentViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
        }

        ApplyRatio();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileDocumentViewModel.HistoryRatio))
        {
            ApplyRatio();
        }
    }

    private void ApplyRatio()
    {
        if (_model is null || _applyingRatio)
        {
            return;
        }

        _applyingRatio = true;
        Layout.RowDefinitions[0].Height = new GridLength(_model.HistoryRatio, GridUnitType.Star);
        Layout.RowDefinitions[2].Height = new GridLength(1 - _model.HistoryRatio, GridUnitType.Star);
        _applyingRatio = false;
    }

    private void OnPaneSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_model is null || _applyingRatio)
        {
            return;
        }

        var history = HistoryPane.Bounds.Height;
        var code = CodePane.Bounds.Height;
        if (history <= 0 || code <= 0)
        {
            return;
        }

        var ratio = Math.Clamp(history / (history + code), MinRatio, MaxRatio);
        if (Math.Abs(ratio - _model.HistoryRatio) > 0.001)
        {
            _model.HistoryRatio = ratio;
        }
    }
}
