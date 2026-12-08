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
        var api = app.MapGroup("/traducoes");

        api.MapPost("/", async ([FromForm(Name = "arquivo")] IFormFile file, [FromForm(Name = "idioma")] int language, TranslationService s, CancellationToken ct) =>
        {
            await using var pdf = file.OpenReadStream();
            var t = await s.UploadAsync(pdf, file.FileName, language, ct);
            return Results.Created($"/traducoes/{t.Id}", t);
        }).DisableAntiforgery();

        api.MapGet("/", (string? cursor, [FromQuery(Name = "limite")] int? limit, [FromQuery(Name = "busca")] string? search,
            [FromQuery(Name = "situacao")] string? status, [FromQuery(Name = "idioma")] string? language, TranslationService s, CancellationToken ct) =>
            s.ListAsync(cursor, limit, TranslationFilter.Parse(search, status, language), ct));
        api.MapGet("/resumo", ([FromQuery(Name = "busca")] string? search, [FromQuery(Name = "idioma")] string? language, TranslationService s, CancellationToken ct) =>
            s.SummaryAsync(TranslationFilter.Parse(search, null, language), ct));
        api.MapGet("/{id:guid}", (Guid id, TranslationService s, CancellationToken ct) => s.GetAsync(id, ct));
        api.MapPost("/{id:guid}/pausar", (Guid id, TranslationService s, CancellationToken ct) => s.PauseAsync(id, ct));
        api.MapDelete("/{id:guid}", async (Guid id, TranslationService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(id, ct);
            return Results.NoContent();
        });
        api.MapPost("/{id:guid}/retomar", (Guid id, TranslationService s, CancellationToken ct) => s.ResumeAsync(id, ct));

        api.MapGet("/{id:guid}/pdf", async (Guid id, TranslationService s, CancellationToken ct) =>
        {
            var pdf = await s.DownloadPdfAsync(id, ct);
            return Results.File(pdf.Content, "application/pdf", pdf.FileName);
        });

        // A capa nunca muda (vem do original), então o navegador pode guardá-la.
        api.MapGet("/{id:guid}/capa", async (Guid id, TranslationService s, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=604800, immutable";
            return Results.File(await s.CoverAsync(id, ct), "image/jpeg");
        });
    }
}
