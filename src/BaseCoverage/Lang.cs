namespace BaseCoverage;

/// <summary>Player-facing text: Spanish when the game language is Spanish, English otherwise.</summary>
internal static class Lang
{
    internal static string T(string en, string es) =>
        Localization.instance?.GetSelectedLanguage() == "Spanish" ? es : en;
}
