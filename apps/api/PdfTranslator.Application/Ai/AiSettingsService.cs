using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Ai;

/// <summary>Cadastro de conexões e modelos de IA, escolha do modelo padrão e criação do cliente que conversa com ele.</summary>
public class AiSettingsService(IAiSettingsRepository repository, ISecretProtector secretProtector, IAiClientFactory clientFactory)
{
    public static IEnumerable<AiProviderDto> Providers() =>
        Enum.GetValues<AiProvider>().Select(provider => new AiProviderDto(
            provider,
            AiProviders.DefaultBaseUrl(provider),
            AiProviders.RequiresApiKey(provider)));

    // ---- Conexões

    public async Task<List<AiConnectionDto>> ListConnectionsAsync(CancellationToken ct = default)
    {
        var connections = await repository.ListConnectionsAsync(ct);
        return connections.Select(AiConnectionDto.From).ToList();
    }

    public async Task<AiConnectionDto> CreateConnectionAsync(SaveAiConnectionRequest request, CancellationToken ct = default)
    {
        var connection = new AiConnection(request.Name, request.Provider, request.BaseUrl, ProtectApiKey(request.ApiKey));
        repository.Add(connection);
        await repository.SaveAsync(ct);
        return AiConnectionDto.From(connection);
    }

    public async Task<AiConnectionDto> UpdateConnectionAsync(Guid id, SaveAiConnectionRequest request, CancellationToken ct = default)
    {
        var connection = await LoadConnectionAsync(id, ct);
        if (request.Provider != connection.Provider)
        {
            throw new InvalidInputException("O provedor de uma conexão não muda; crie uma conexão nova.");
        }

        connection.Update(request.Name, request.BaseUrl);
        if (request.ApiKey != null)
        {
            connection.SetApiKey(ProtectApiKey(request.ApiKey));
        }

        await repository.SaveAsync(ct);
        return AiConnectionDto.From(connection);
    }

    public async Task DeleteConnectionAsync(Guid id, CancellationToken ct = default)
    {
        var connection = await LoadConnectionAsync(id, ct);
        repository.Remove(connection);
        await repository.SaveAsync(ct);
    }

    // ---- Modelos

    public async Task<List<AiModelDto>> ListModelsAsync(CancellationToken ct = default)
    {
        var models = await repository.ListModelsAsync(ct);
        return models.Select(AiModelDto.From).ToList();
    }

    public async Task<AiModelDto> CreateModelAsync(SaveAiModelRequest request, CancellationToken ct = default)
    {
        await LoadConnectionAsync(request.ConnectionId, ct); // 404 se a conexão não existe

        var model = new AiModel(request.ConnectionId, request.Name ?? "", request.ModelId);
        repository.Add(model);

        // O primeiro modelo cadastrado vira padrão, para a tradução já funcionar.
        bool hasNoDefaultModel = await repository.GetDefaultModelAsync(ct) == null;
        if (request.IsDefault || hasNoDefaultModel)
        {
            await MakeDefaultAsync(model, ct);
        }

        await repository.SaveAsync(ct);
        return AiModelDto.From(model);
    }

    public async Task<AiModelDto> UpdateModelAsync(Guid id, SaveAiModelRequest request, CancellationToken ct = default)
    {
        var model = await LoadModelAsync(id, ct);
        if (request.ConnectionId != model.ConnectionId)
        {
            throw new InvalidInputException("A conexão de um modelo não muda; cadastre o modelo na outra conexão.");
        }

        model.Update(request.Name ?? "", request.ModelId);
        if (request.IsDefault)
        {
            await MakeDefaultAsync(model, ct);
        }

        await repository.SaveAsync(ct);
        return AiModelDto.From(model);
    }

    public async Task<AiModelDto> SetDefaultModelAsync(Guid id, CancellationToken ct = default)
    {
        var model = await LoadModelAsync(id, ct);
        await MakeDefaultAsync(model, ct);
        await repository.SaveAsync(ct);
        return AiModelDto.From(model);
    }

    public async Task DeleteModelAsync(Guid id, CancellationToken ct = default)
    {
        var model = await LoadModelAsync(id, ct);
        repository.Remove(model);
        await repository.SaveAsync(ct);
    }

    /// <summary>Manda um prompt curto ao modelo para conferir URL, chave e id do modelo.</summary>
    public async Task<AiModelTestResult> TestModelAsync(Guid id, CancellationToken ct = default)
    {
        var model = await LoadModelAsync(id, ct);
        var client = await CreateClientAsync(model, ct);
        try
        {
            var reply = await client.CompleteAsync("Reply with only the word OK.", maxTokens: 16, ct);
            return new(Ok: true, $"Resposta do modelo: {reply}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new(Ok: false, exception.Message);
        }
    }

    /// <summary>Cliente do modelo padrão (o que o worker usa para traduzir).</summary>
    public async Task<IAiClient> CreateDefaultClientAsync(CancellationToken ct = default)
    {
        var defaultModel = await repository.GetDefaultModelAsync(ct)
            ?? throw new InvalidOperationException(
                "Nenhum modelo de IA padrão cadastrado. Cadastre uma conexão e um modelo em /ai e retome a tradução.");
        return await CreateClientAsync(defaultModel, ct);
    }

    /// <summary>
    /// Na primeira inicialização após a criação deste cadastro, transforma a configuração antiga (LmStudio:Url)
    /// em conexão + modelo padrão, para a instalação existente continuar traduzindo sem configurar nada.
    /// </summary>
    public async Task ImportLegacyLmStudioAsync(string? url, string modelId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var existingConnections = await repository.ListConnectionsAsync(ct);
        if (existingConnections.Count > 0)
        {
            return;
        }

        var connection = new AiConnection("LM Studio", AiProvider.LmStudio, url, protectedApiKey: null);
        repository.Add(connection);

        var model = new AiModel(connection.Id, name: modelId, modelId);
        model.SetDefault(true);
        repository.Add(model);

        await repository.SaveAsync(ct);
    }

    async Task<IAiClient> CreateClientAsync(AiModel model, CancellationToken ct)
    {
        var connection = await LoadConnectionAsync(model.ConnectionId, ct);
        string? apiKey = connection.ProtectedApiKey == null ? null : secretProtector.Unprotect(connection.ProtectedApiKey);
        return clientFactory.Create(connection.Provider, connection.EffectiveBaseUrl, apiKey, model.ModelId);
    }

    async Task MakeDefaultAsync(AiModel newDefault, CancellationToken ct)
    {
        foreach (var model in await repository.ListModelsAsync(ct))
        {
            model.SetDefault(false);
        }

        newDefault.SetDefault(true);
    }

    string? ProtectApiKey(string? apiKey) =>
        string.IsNullOrWhiteSpace(apiKey) ? null : secretProtector.Protect(apiKey.Trim());

    async Task<AiConnection> LoadConnectionAsync(Guid id, CancellationToken ct) =>
        await repository.GetConnectionAsync(id, ct) ?? throw new NotFoundException("Conexão de IA não encontrada.");

    async Task<AiModel> LoadModelAsync(Guid id, CancellationToken ct) =>
        await repository.GetModelAsync(id, ct) ?? throw new NotFoundException("Modelo de IA não encontrado.");
}
