using System.Text.Json.Serialization;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

// Os nomes JSON (em português) são o contrato com o front-end (apps/web/src/api.js): não mudar sem atualizar o front.

/// <summary>O que a API devolve sobre uma tradução.</summary>
public record TranslationDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("arquivo")] string FileName,
    [property: JsonPropertyName("idiomaDestino")] string TargetLanguage,
    [property: JsonPropertyName("idiomaOrigem")] string? SourceLanguage,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("totalPaginas")] int TotalPages,
    [property: JsonPropertyName("paginasTraduzidas")] int TranslatedPages,
    [property: JsonPropertyName("erro")] string? Error,
    [property: JsonPropertyName("criadoEm")] DateTime CreatedAt,
    [property: JsonPropertyName("atualizadoEm")] DateTime UpdatedAt)
{
    public static TranslationDto From(Translation translation) => new(
        translation.Id,
        translation.FileName,
        translation.TargetLanguage,
        translation.SourceLanguage,
        StatusNames.Of(translation.Status),
        translation.TotalPages,
        translation.TranslatedPages,
        translation.Error,
        translation.CreatedAt,
        translation.UpdatedAt);
}

public record TranslationPage(
    [property: JsonPropertyName("itens")] IEnumerable<TranslationDto> Items,
    [property: JsonPropertyName("proximo")] string? Next);

public record PdfDownload(Stream Content, string FileName);
