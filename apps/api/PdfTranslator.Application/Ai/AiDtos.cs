using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Ai;

/// <summary>Conexão como a API devolve. A chave nunca sai do servidor: só se ela existe.</summary>
public record AiConnectionDto(Guid Id, string Name, AiProvider Provider, string BaseUrl, bool HasApiKey, DateTime CreatedAt)
{
    public static AiConnectionDto From(AiConnection connection) => new(
        connection.Id,
        connection.Name,
        connection.Provider,
        connection.EffectiveBaseUrl,
        HasApiKey: connection.ProtectedApiKey != null,
        connection.CreatedAt);
}

public record AiModelDto(Guid Id, Guid ConnectionId, string Name, string ModelId, bool IsDefault, DateTime CreatedAt)
{
    public static AiModelDto From(AiModel model) => new(
        model.Id,
        model.ConnectionId,
        model.Name,
        model.ModelId,
        model.IsDefault,
        model.CreatedAt);
}

public record AiProviderDto(AiProvider Provider, string? DefaultBaseUrl, bool RequiresApiKey);

/// <param name="ApiKey">Na edição: null mantém a chave atual; "" remove.</param>
public record SaveAiConnectionRequest(string Name, AiProvider Provider, string? BaseUrl, string? ApiKey);

public record SaveAiModelRequest(Guid ConnectionId, string? Name, string ModelId, bool IsDefault = false);

public record AiModelTestResult(bool Ok, string Message);
