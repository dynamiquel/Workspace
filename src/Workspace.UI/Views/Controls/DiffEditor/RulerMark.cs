using Avalonia.Media;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>A coloured band on the <see cref="OverviewRuler"/>. Lane 0 is the left half, 1 the right half, -1 the full width.</summary>
public readonly record struct RulerMark(double Row, double Rows, IBrush Brush, int Lane);
