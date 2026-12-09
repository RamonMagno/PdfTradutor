namespace PdfTranslator.Domain.Translations;

/// <summary>Idiomas de destino suportados. A opção (1, 2, 3) é o que o cliente envia no upload.</summary>
public static class Languages
{
    static readonly (string Code, string EnglishName)[] Supported =
    [
        ("pt", "Portuguese"),
        ("en", "English"),
        ("es", "Spanish"),
    ];

    public static string? CodeFromOption(int option)
    {
        bool isValidOption = option >= 1 && option <= Supported.Length;
        return isValidOption ? Supported[option - 1].Code : null;
    }

    // O modelo de tradução recebe o nome do idioma em inglês.
    public static string EnglishName(string code) =>
        Supported.First(language => language.Code == code).EnglishName;
}
