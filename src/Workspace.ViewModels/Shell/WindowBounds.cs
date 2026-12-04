namespace Workspace.ViewModels.Shell;

/// <summary>Main window placement; width and height are the restored (not maximized) size.</summary>
public sealed record WindowBounds(int? X, int? Y, double Width, double Height, bool Maximized);
