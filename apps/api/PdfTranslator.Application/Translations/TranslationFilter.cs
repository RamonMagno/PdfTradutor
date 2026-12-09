using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>
/// Filtro da listagem e do resumo. Busca "inteligente": cada palavra precisa aparecer no nome do arquivo
/// (sem diferenciar maiúsculas nem acentos; hífen, ponto e sublinhado contam como espaço) ou ser um idioma
/// ("inglês", "en", "português"...), que então casa com o idioma de origem ou de destino.
/// </summary>
public record TranslationFilter(IReadOnlyList<SearchTerm> Terms, IReadOnlyList<TranslationStatus> Statuses, string? TargetLanguage)
{
    public static readonly TranslationFilter None = new([], [], null);

    const int MaxTerms = 6;
    const int MaxTermLength = 60;

    static readonly char[] WordSeparators = [' ', '-', '_', '.', ',', ';', '/', '\\', '(', ')'];
    static readonly string[] TargetLanguageCodes = ["pt", "en", "es"];

    // Apelido (já sem acento, minúsculo) → código do idioma. O nome em inglês (origem) sai de Languages.EnglishName.
    static readonly Dictionary<string, string> LanguageAliases = new()
    {
        ["pt"] = "pt",
        ["portugues"] = "pt",
        ["portuguese"] = "pt",
        ["ptbr"] = "pt",
        ["en"] = "en",
        ["ingles"] = "en",
        ["english"] = "en",
        ["es"] = "es",
        ["espanhol"] = "es",
        ["spanish"] = "es",
        ["espanol"] = "es",
    };

    /// <param name="search">Texto livre (parâmetro busca).</param>
    /// <param name="statuses">Nomes de status da API separados por vírgula (parâmetro situacao), ex.: "NaFila,Traduzindo".</param>
    /// <param name="targetLanguage">pt, en ou es (parâmetro idioma).</param>
    public static TranslationFilter Parse(string? search, string? statuses, string? targetLanguage)
    {
        var terms = ParseTerms(search);
        var parsedStatuses = ParseStatuses(statuses);
        var language = ParseTargetLanguage(targetLanguage);
        return new(terms, parsedStatuses, language);
    }

    static List<SearchTerm> ParseTerms(string? search)
    {
        return Normalize(search ?? "")
            .Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .Take(MaxTerms)
            .Select(word => word.Length > MaxTermLength ? word[..MaxTermLength] : word)
            .Select(CreateTerm)
            .ToList();
    }

    static SearchTerm CreateTerm(string word)
    {
        if (LanguageAliases.TryGetValue(word, out var languageCode))
        {
            return new SearchTerm(word, Languages.EnglishName(languageCode), languageCode);
        }

        return new SearchTerm(word, SourceLanguage: null, TargetLanguage: null);
    }

    static List<TranslationStatus> ParseStatuses(string? statuses)
    {
        var allStatuses = Enum.GetValues<TranslationStatus>();
        var parsed = new List<TranslationStatus>();
        var names = (statuses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var name in names)
        {
            if (!allStatuses.Any(status => StatusNames.Of(status) == name))
            {
                string validNames = string.Join(", ", allStatuses.Select(StatusNames.Of));
                throw new InvalidInputException($"situacao inválida: {name}. Use {validNames}.");
            }

            var status = StatusNames.Parse(name);
            if (!parsed.Contains(status))
            {
                parsed.Add(status);
            }
        }

        return parsed;
    }

    static string? ParseTargetLanguage(string? targetLanguage)
    {
        if (string.IsNullOrWhiteSpace(targetLanguage))
        {
            return null;
        }

        var language = targetLanguage.Trim().ToLowerInvariant();
        if (!TargetLanguageCodes.Contains(language))
        {
            throw new InvalidInputException("idioma deve ser pt, en ou es.");
        }

        return language;
    }

    /// <summary>Minúsculas e sem acentos: "Tradução" → "traducao".</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text.Normalize(NormalizationForm.FormD))
        {
            bool isAccentMark = CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;
            if (!isAccentMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
}

/// <summary>Uma palavra da busca. Se for um idioma, SourceLanguage (nome em inglês) e TargetLanguage (código) vêm preenchidos.</summary>
public record SearchTerm(string Text, string? SourceLanguage, string? TargetLanguage);

/// <summary>Contagem por status para o cabeçalho da lista. Chaves = nomes de status da API.</summary>
public record TranslationSummary(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("porSituacao")] Dictionary<string, int> ByStatus);
