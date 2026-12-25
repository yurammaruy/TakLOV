namespace TakLOV;

internal static class Languages
{
    public const string Auto = "auto";

    // Português e os idiomas do cliente global do FFXIV.
    // Código usado pelo Google, nome na tela e nome em inglês para o Gemini.
    public static readonly (string Code, string Label, string English)[] All =
    [
        (Auto, "Detectar", "the detected language"),
        ("pt", "Português", "Brazilian Portuguese"),
        ("en", "Inglês", "English"),
        ("fr", "Francês", "French"),
        ("de", "Alemão", "German"),
        ("ja", "Japonês", "Japanese"),
    ];

    public static string Label(string code) => Find(code).Label;

    public static string English(string code) => Find(code).English;

    private static (string Code, string Label, string English) Find(string code)
    {
        foreach (var language in All)
        {
            if (language.Code == code)
                return language;
        }

        return All[0];
    }
}
