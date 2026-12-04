using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using Workspace.UI.Services;
using Workspace.ViewModels.Documents;
using TextMateInstallation = AvaloniaEdit.TextMate.TextMate.Installation;

namespace Workspace.UI.Views.Controls;

/// <summary>Editor wiring for <see cref="CodeViewModel"/>: TextMate grammar and the font setting. Ctrl+F is the editor's own search panel.</summary>
public partial class CodeView : UserControl
{
    private CodeViewModel? _model;
    private TextMateInstallation? _textMate;

    public CodeView()
    {
        InitializeComponent();
        Editor.Options.HighlightCurrentLine = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _textMate ??= Editor.InstallTextMate(TextMateRegistry.Options);
        ApplyFont();
        ApplyGrammar();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _textMate?.Dispose();
        _textMate = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
        }

        _model = DataContext as CodeViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
        }

        ApplyDocument();
        ApplyFont();
        ApplyGrammar();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeViewModel.Text))
        {
            ApplyDocument();
        }
        else if (e.PropertyName == nameof(CodeViewModel.LanguageId))
        {
            ApplyGrammar();
        }
    }

    private void ApplyDocument() => Editor.Document = new TextDocument(_model?.Text ?? "");

    private void ApplyFont()
    {
        if (_model is null)
        {
            return;
        }

        Editor.FontFamily = string.IsNullOrWhiteSpace(_model.CustomFontFamily)
            ? this.TryFindResource("Workspace.Font.Mono", out var family) && family is FontFamily mono ? mono : new FontFamily("JetBrains Mono")
            : new FontFamily(_model.CustomFontFamily);
        Editor.FontSize = _model.FontSize;
    }

    private void ApplyGrammar() => _textMate?.SetGrammar(TextMateRegistry.GetScope(_model?.LanguageId));
}
