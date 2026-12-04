namespace Workspace.Core.Text;

/// <param name="Terminator"><c>\r\n</c>, <c>\n</c>, <c>\r</c>, or empty for a last line without one.</param>
public sealed record TextLine(string Content, string Terminator);
