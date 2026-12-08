using System.Globalization;
using System.Text;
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
    const int MaxTerms = 6, MaxTermLength = 60;

    // Apelido (já sem acento, minúsculo) → código do idioma. O nome em inglês (origem) sai de Languages.EnglishName.
    static readonly Dictionary<string, string> LanguageAliases = new()
    {
        ["pt"] = "pt", ["portugues"] = "pt", ["portuguese"] = "pt", ["ptbr"] = "pt",
        ["en"] = "en", ["ingles"] = "en", ["english"] = "en",
        ["es"] = "es", ["espanhol"] = "es", ["spanish"] = "es", ["espanol"] = "es",
    };

    /// <param name="search">Texto livre (parâmetro busca).</param>
    /// <param name="statuses">Nomes de status da API separados por vírgula (parâmetro situacao), ex.: "NaFila,Traduzindo".</param>
    /// <param name="targetLanguage">pt, en ou es (parâmetro idioma).</param>
    public static TranslationFilter Parse(string? search, string? statuses, string? targetLanguage)
    {
        var terms = Normalize(search ?? "")
            .Split([' ', '-', '_', '.', ',', ';', '/', '\\', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Distinct().Take(MaxTerms)
            .Select(w => w.Length > MaxTermLength ? w[..MaxTermLength] : w)
            .Select(w => LanguageAliases.TryGetValue(w, out var code)
                ? new SearchTerm(w, Languages.EnglishName(code), code)
                : new SearchTerm(w, null, null))
            .ToList();

        var parsed = new List<TranslationStatus>();
        foreach (var name in (statuses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var s = Enum.GetValues<TranslationStatus>().Cast<TranslationStatus?>().FirstOrDefault(x => StatusNames.Of(x!.Value) == name)
                ?? throw new InvalidInputException($"situacao inválida: {name}. Use {string.Join(", ", Enum.GetValues<TranslationStatus>().Select(StatusNames.Of))}.");
            if (!parsed.Contains(s)) parsed.Add(s);
        }

        var lang = string.IsNullOrWhiteSpace(targetLanguage) ? null : targetLanguage.Trim().ToLowerInvariant();
        if (lang is not (null or "pt" or "en" or "es")) throw new InvalidInputException("idioma deve ser pt, en ou es.");

        return new(terms, parsed, lang);
    }

    /// <summary>Minúsculas e sem acentos: "Tradução" → "traducao".</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
}

/// <summary>Uma palavra da busca. Se for um idioma, SourceLanguage (nome em inglês) e TargetLanguage (código) vêm preenchidos.</summary>
public record SearchTerm(string Text, string? SourceLanguage, string? TargetLanguage);

/// <summary>Contagem por status para o cabeçalho da lista. Chaves = nomes de status da API.</summary>
public record TranslationSummary(
    [property: System.Text.Json.Serialization.JsonPropertyName("total")] int Total,
    [property: System.Text.Json.Serialization.JsonPropertyName("porSituacao")] Dictionary<string, int> ByStatus);
