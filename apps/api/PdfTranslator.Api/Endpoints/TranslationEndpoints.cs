using Microsoft.AspNetCore.Mvc;
using PdfTranslator.Application.Translations;

namespace PdfTranslator.Api.Endpoints;

/// <summary>
/// Rotas HTTP de /traducoes. Só traduzem HTTP ↔ casos de uso; a lógica fica no TranslationService.
/// Rotas e nomes de parâmetros (em português) são o contrato com o front-end (apps/web/src/api.js).
/// </summary>
public static class TranslationEndpoints
{
    public static void MapTranslations(this IEndpointRouteBuilder app)
    {
        var translations = app.MapGroup("/traducoes");

        translations.MapPost("/", Upload).DisableAntiforgery();
        translations.MapGet("/", List);
        translations.MapGet("/resumo", Summary);
        translations.MapGet("/{id:guid}", Get);
        translations.MapPost("/{id:guid}/pausar", Pause);
        translations.MapPost("/{id:guid}/retomar", Resume);
        translations.MapPost("/{id:guid}/iniciar", StartNow);
        translations.MapDelete("/{id:guid}", Delete);
        translations.MapGet("/{id:guid}/pdf", DownloadPdf);
        translations.MapGet("/{id:guid}/capa", Cover);
    }

    static async Task<IResult> Upload(
        [FromForm(Name = "arquivo")] IFormFile file,
        [FromForm(Name = "idioma")] int languageOption,
        TranslationService service,
        CancellationToken ct)
    {
        await using var pdf = file.OpenReadStream();
        var translation = await service.UploadAsync(pdf, file.FileName, languageOption, ct);
        return Results.Created($"/traducoes/{translation.Id}", translation);
    }

    static Task<TranslationPage> List(
        string? cursor,
        [FromQuery(Name = "limite")] int? limit,
        [FromQuery(Name = "busca")] string? search,
        [FromQuery(Name = "situacao")] string? statuses,
        [FromQuery(Name = "idioma")] string? targetLanguage,
        TranslationService service,
        CancellationToken ct)
    {
        var filter = TranslationFilter.Parse(search, statuses, targetLanguage);
        return service.ListAsync(cursor, limit, filter, ct);
    }

    static Task<TranslationSummary> Summary(
        [FromQuery(Name = "busca")] string? search,
        [FromQuery(Name = "idioma")] string? targetLanguage,
        TranslationService service,
        CancellationToken ct)
    {
        var filter = TranslationFilter.Parse(search, statuses: null, targetLanguage);
        return service.SummaryAsync(filter, ct);
    }

    static Task<TranslationDto> Get(Guid id, TranslationService service, CancellationToken ct) =>
        service.GetAsync(id, ct);

    static Task<TranslationDto> Pause(Guid id, TranslationService service, CancellationToken ct) =>
        service.PauseAsync(id, ct);

    static Task<TranslationDto> Resume(Guid id, TranslationService service, CancellationToken ct) =>
        service.ResumeAsync(id, ct);

    static Task<TranslationDto> StartNow(Guid id, TranslationService service, CancellationToken ct) =>
        service.StartNowAsync(id, ct);

    static async Task<IResult> Delete(Guid id, TranslationService service, CancellationToken ct)
    {
        await service.DeleteAsync(id, ct);
        return Results.NoContent();
    }

    static async Task<IResult> DownloadPdf(Guid id, TranslationService service, CancellationToken ct)
    {
        var download = await service.DownloadPdfAsync(id, ct);
        return Results.File(download.Content, "application/pdf", download.FileName);
    }

    // A capa nunca muda (vem do original), então o navegador pode guardá-la.
    static async Task<IResult> Cover(Guid id, TranslationService service, HttpContext httpContext, CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "public, max-age=604800, immutable";
        var cover = await service.CoverAsync(id, ct);
        return Results.File(cover, "image/jpeg");
    }
}
