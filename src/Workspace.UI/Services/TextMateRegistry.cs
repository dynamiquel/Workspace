using TextMateSharp.Grammars;

namespace Workspace.UI.Services;

/// <summary>
/// One TextMate grammar registry for every code view. Grammars and the theme are read-only and shared;
/// each editor installs its own <c>TextMate.Installation</c>.
/// </summary>
public static class TextMateRegistry
{
    private static readonly Lazy<RegistryOptions> LazyOptions = new(() => new RegistryOptions(ThemeName.DarkPlus));

    public static RegistryOptions Options => LazyOptions.Value;

    /// <summary>Scope name for a language id from <c>CodeViewModel.GetLanguageId</c>, or null for plain text.</summary>
    public static string? GetScope(string? languageId)
    {
        if (string.IsNullOrEmpty(languageId) || languageId == "plaintext")
        {
            return null;
        }

        try
        {
            return Options.GetScopeByLanguageId(languageId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
