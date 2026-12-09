namespace PdfTranslator.Domain.Translations;

/// <summary>
/// Nome de cada status como é gravado no banco e exposto na API (em português, da versão original).
/// Não alterar sem migrar os dados e o front-end.
/// </summary>
public static class StatusNames
{
    public static string Of(TranslationStatus status) => status switch
    {
        TranslationStatus.Queued => "NaFila",
        TranslationStatus.Translating => "Traduzindo",
        TranslationStatus.Paused => "Pausado",
        TranslationStatus.Completed => "Concluido",
        TranslationStatus.Failed => "Erro",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static TranslationStatus Parse(string name) =>
        Enum.GetValues<TranslationStatus>().First(status => Of(status) == name);
}
