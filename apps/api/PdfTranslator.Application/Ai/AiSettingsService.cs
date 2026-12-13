using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Ai;

/// <summary>
/// Cadastro de conexões e modelos de IA, escolha do modelo padrão e criação do cliente que conversa com ele.
/// Cada usuário tem as próprias conexões, modelos e modelo padrão; o worker pede o cliente pelo dono da tradução.
/// </summary>
public class AiSettingsService(
    IAiSettingsRepository repository,
    ISecretProtector secretProtector,
    IAiClientFactory clientFactory,
    ICurrentUser currentUser)
{
    /// <summary>Dono das conexões criadas pela configuração antiga; o primeiro usuário que entrar as adota.</summary>
    const string NoOwner = "";

    public static IEnumerable<AiProviderDto> Providers() =>
        Enum.GetValues<AiProvider>().Select(provider => new AiProviderDto(
            provider,
            AiProviders.DefaultBaseUrl(provider),
            AiProviders.RequiresApiKey(provider)));

    // ---- Conexões

    public async Task<List<AiConnectionDto>> ListConnectionsAsync(CancellationToken ct = default)
    {
        var connections = await repository.ListConnectionsAsync(currentUser.Id, ct);
        return connections.Select(AiConnectionDto.From).ToList();
    }

    public async Task<AiConnectionDto> CreateConnectionAsync(SaveAiConnectionRequest request, CancellationToken ct = default)
    {
        var connection = new AiConnection(
            currentUser.Id,
            request.Name,
            request.Provider,
            request.BaseUrl,
            ProtectApiKey(request.ApiKey));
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
        var models = await repository.ListModelsAsync(currentUser.Id, ct);
        return models.Select(AiModelDto.From).ToList();
    }

    public async Task<AiModelDto> CreateModelAsync(SaveAiModelRequest request, CancellationToken ct = default)
    {
        await LoadConnectionAsync(request.ConnectionId, ct); // 404 se a conexão não existe ou é de outro usuário

        var model = new AiModel(currentUser.Id, request.ConnectionId, request.Name ?? "", request.ModelId);
        repository.Add(model);

        // O primeiro modelo cadastrado vira padrão, para a tradução já funcionar.
        bool hasNoDefaultModel = await repository.GetDefaultModelAsync(currentUser.Id, ct) == null;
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

    /// <summary>Cliente do modelo padrão do dono (o que o worker usa para traduzir as traduções dele).</summary>
    public async Task<IAiClient> CreateDefaultClientAsync(string ownerId, CancellationToken ct = default)
    {
        var defaultModel = await repository.GetDefaultModelAsync(ownerId, ct)
            ?? throw new InvalidOperationException(
                "Nenhum modelo de IA padrão cadastrado. Cadastre uma conexão e um modelo em /ai e retome a tradução.");
        return await CreateClientAsync(defaultModel, ct);
    }

    /// <summary>
    /// Na primeira inicialização após a criação deste cadastro, transforma a configuração antiga (LmStudio:Url)
    /// em conexão + modelo padrão, para a instalação existente continuar traduzindo sem configurar nada.
    /// Fica sem dono até o primeiro usuário entrar e adotá-la (AdoptOrphansAsync).
    /// </summary>
    public async Task ImportLegacyLmStudioAsync(string? url, string modelId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (await repository.AnyConnectionAsync(ct))
        {
            return;
        }

        var connection = new AiConnection(NoOwner, "LM Studio", AiProvider.LmStudio, url, protectedApiKey: null);
        repository.Add(connection);

        var model = new AiModel(NoOwner, connection.Id, name: modelId, modelId);
        model.SetDefault(true);
        repository.Add(model);

        await repository.SaveAsync(ct);
    }

    /// <summary>
    /// shortcut: o primeiro usuário que entra fica com as conexões e modelos de antes do login (sem dono),
    /// inclusive a conexão criada por ImportLegacyLmStudioAsync; remover quando não houver mais instalação antiga.
    /// </summary>
    public Task AdoptOrphansAsync(string ownerId, CancellationToken ct = default) =>
        repository.AdoptOrphansAsync(ownerId, ct);

    // Não confere o dono: o modelo já foi conferido (ou veio do dono da tradução) e a conexão é sempre do mesmo dono.
    async Task<IAiClient> CreateClientAsync(AiModel model, CancellationToken ct)
    {
        var connection = await repository.GetConnectionAsync(model.ConnectionId, ct)
            ?? throw new NotFoundException("Conexão de IA não encontrada.");
        string? apiKey = connection.ProtectedApiKey == null ? null : secretProtector.Unprotect(connection.ProtectedApiKey);
        return clientFactory.Create(connection.Provider, connection.EffectiveBaseUrl, apiKey, model.ModelId);
    }

    async Task MakeDefaultAsync(AiModel newDefault, CancellationToken ct)
    {
        foreach (var model in await repository.ListModelsAsync(newDefault.OwnerId, ct))
        {
            model.SetDefault(false);
        }

        newDefault.SetDefault(true);
    }

    string? ProtectApiKey(string? apiKey) =>
        string.IsNullOrWhiteSpace(apiKey) ? null : secretProtector.Protect(apiKey.Trim());

    // Recurso de outro usuário também dá 404, para não revelar que existe.
    async Task<AiConnection> LoadConnectionAsync(Guid id, CancellationToken ct)
    {
        var connection = await repository.GetConnectionAsync(id, ct);
        if (connection == null || connection.OwnerId != currentUser.Id)
        {
            throw new NotFoundException("Conexão de IA não encontrada.");
        }

        return connection;
    }

    async Task<AiModel> LoadModelAsync(Guid id, CancellationToken ct)
    {
        var model = await repository.GetModelAsync(id, ct);
        if (model == null || model.OwnerId != currentUser.Id)
        {
            throw new NotFoundException("Modelo de IA não encontrado.");
        }

        return model;
    }
}
