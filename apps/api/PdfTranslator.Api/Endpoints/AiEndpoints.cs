using PdfTranslator.Application.Ai;

namespace PdfTranslator.Api.Endpoints;

/// <summary>Cadastro de provedores de IA: conexões (URL + chave) e modelos. Só traduzem HTTP ↔ AiSettingsService.</summary>
public static class AiEndpoints
{
    public static void MapAi(this IEndpointRouteBuilder app)
    {
        var ai = app.MapGroup("/ai");

        ai.MapGet("/providers", () => AiSettingsService.Providers());

        var connections = ai.MapGroup("/connections");
        connections.MapGet("/", (AiSettingsService s, CancellationToken ct) => s.ListConnectionsAsync(ct));
        connections.MapPost("/", async (SaveAiConnectionRequest r, AiSettingsService s, CancellationToken ct) =>
        {
            var c = await s.CreateConnectionAsync(r, ct);
            return Results.Created($"/ai/connections/{c.Id}", c);
        });
        connections.MapPut("/{id:guid}", (Guid id, SaveAiConnectionRequest r, AiSettingsService s, CancellationToken ct) => s.UpdateConnectionAsync(id, r, ct));
        connections.MapDelete("/{id:guid}", async (Guid id, AiSettingsService s, CancellationToken ct) =>
        {
            await s.DeleteConnectionAsync(id, ct);
            return Results.NoContent();
        });

        var models = ai.MapGroup("/models");
        models.MapGet("/", (AiSettingsService s, CancellationToken ct) => s.ListModelsAsync(ct));
        models.MapPost("/", async (SaveAiModelRequest r, AiSettingsService s, CancellationToken ct) =>
        {
            var m = await s.CreateModelAsync(r, ct);
            return Results.Created($"/ai/models/{m.Id}", m);
        });
        models.MapPut("/{id:guid}", (Guid id, SaveAiModelRequest r, AiSettingsService s, CancellationToken ct) => s.UpdateModelAsync(id, r, ct));
        models.MapPost("/{id:guid}/default", (Guid id, AiSettingsService s, CancellationToken ct) => s.SetDefaultModelAsync(id, ct));
        models.MapPost("/{id:guid}/test", (Guid id, AiSettingsService s, CancellationToken ct) => s.TestModelAsync(id, ct));
        models.MapDelete("/{id:guid}", async (Guid id, AiSettingsService s, CancellationToken ct) =>
        {
            await s.DeleteModelAsync(id, ct);
            return Results.NoContent();
        });
    }
}
