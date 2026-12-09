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
        connections.MapGet("/", ListConnections);
        connections.MapPost("/", CreateConnection);
        connections.MapPut("/{id:guid}", UpdateConnection);
        connections.MapDelete("/{id:guid}", DeleteConnection);

        var models = ai.MapGroup("/models");
        models.MapGet("/", ListModels);
        models.MapPost("/", CreateModel);
        models.MapPut("/{id:guid}", UpdateModel);
        models.MapPost("/{id:guid}/default", SetDefaultModel);
        models.MapPost("/{id:guid}/test", TestModel);
        models.MapDelete("/{id:guid}", DeleteModel);
    }

    // ---- Conexões

    static Task<List<AiConnectionDto>> ListConnections(AiSettingsService service, CancellationToken ct) =>
        service.ListConnectionsAsync(ct);

    static async Task<IResult> CreateConnection(SaveAiConnectionRequest request, AiSettingsService service, CancellationToken ct)
    {
        var connection = await service.CreateConnectionAsync(request, ct);
        return Results.Created($"/ai/connections/{connection.Id}", connection);
    }

    static Task<AiConnectionDto> UpdateConnection(
        Guid id,
        SaveAiConnectionRequest request,
        AiSettingsService service,
        CancellationToken ct) =>
        service.UpdateConnectionAsync(id, request, ct);

    static async Task<IResult> DeleteConnection(Guid id, AiSettingsService service, CancellationToken ct)
    {
        await service.DeleteConnectionAsync(id, ct);
        return Results.NoContent();
    }

    // ---- Modelos

    static Task<List<AiModelDto>> ListModels(AiSettingsService service, CancellationToken ct) =>
        service.ListModelsAsync(ct);

    static async Task<IResult> CreateModel(SaveAiModelRequest request, AiSettingsService service, CancellationToken ct)
    {
        var model = await service.CreateModelAsync(request, ct);
        return Results.Created($"/ai/models/{model.Id}", model);
    }

    static Task<AiModelDto> UpdateModel(Guid id, SaveAiModelRequest request, AiSettingsService service, CancellationToken ct) =>
        service.UpdateModelAsync(id, request, ct);

    static Task<AiModelDto> SetDefaultModel(Guid id, AiSettingsService service, CancellationToken ct) =>
        service.SetDefaultModelAsync(id, ct);

    static Task<AiModelTestResult> TestModel(Guid id, AiSettingsService service, CancellationToken ct) =>
        service.TestModelAsync(id, ct);

    static async Task<IResult> DeleteModel(Guid id, AiSettingsService service, CancellationToken ct)
    {
        await service.DeleteModelAsync(id, ct);
        return Results.NoContent();
    }
}
