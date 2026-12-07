using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Ai;

/// <summary>Cadastro de conexões e modelos de IA, escolha do modelo padrão e criação do cliente que conversa com ele.</summary>
public class AiSettingsService(IAiSettingsRepository repo, ISecretProtector secrets, IAiClientFactory clients)
{
    public static IEnumerable<AiProviderDto> Providers() =>
        Enum.GetValues<AiProvider>().Select(p => new AiProviderDto(p, AiProviders.DefaultBaseUrl(p), AiProviders.RequiresApiKey(p)));

    // ---- Conexões

    public async Task<List<AiConnectionDto>> ListConnectionsAsync(CancellationToken ct = default) =>
        [.. (await repo.ListConnectionsAsync(ct)).Select(AiConnectionDto.From)];

    public async Task<AiConnectionDto> CreateConnectionAsync(SaveAiConnectionRequest r, CancellationToken ct = default)
    {
        var c = new AiConnection(r.Name, r.Provider, r.BaseUrl, Protect(r.ApiKey));
        repo.Add(c);
        await repo.SaveAsync(ct);
        return AiConnectionDto.From(c);
    }

    public async Task<AiConnectionDto> UpdateConnectionAsync(Guid id, SaveAiConnectionRequest r, CancellationToken ct = default)
    {
        var c = await LoadConnection(id, ct);
        if (r.Provider != c.Provider) throw new InvalidInputException("O provedor de uma conexão não muda; crie uma conexão nova.");
        c.Update(r.Name, r.BaseUrl);
        if (r.ApiKey != null) c.SetApiKey(Protect(r.ApiKey));
        await repo.SaveAsync(ct);
        return AiConnectionDto.From(c);
    }

    public async Task DeleteConnectionAsync(Guid id, CancellationToken ct = default)
    {
        repo.Remove(await LoadConnection(id, ct));
        await repo.SaveAsync(ct);
    }

    // ---- Modelos

    public async Task<List<AiModelDto>> ListModelsAsync(CancellationToken ct = default) =>
        [.. (await repo.ListModelsAsync(ct)).Select(AiModelDto.From)];

    public async Task<AiModelDto> CreateModelAsync(SaveAiModelRequest r, CancellationToken ct = default)
    {
        await LoadConnection(r.ConnectionId, ct);
        var m = new AiModel(r.ConnectionId, r.Name ?? "", r.ModelId);
        repo.Add(m);
        // O primeiro modelo cadastrado vira padrão, para a tradução já funcionar.
        if (r.IsDefault || await repo.GetDefaultModelAsync(ct) == null) await MakeDefault(m, ct);
        await repo.SaveAsync(ct);
        return AiModelDto.From(m);
    }

    public async Task<AiModelDto> UpdateModelAsync(Guid id, SaveAiModelRequest r, CancellationToken ct = default)
    {
        var m = await LoadModel(id, ct);
        if (r.ConnectionId != m.ConnectionId) throw new InvalidInputException("A conexão de um modelo não muda; cadastre o modelo na outra conexão.");
        m.Update(r.Name ?? "", r.ModelId);
        if (r.IsDefault) await MakeDefault(m, ct);
        await repo.SaveAsync(ct);
        return AiModelDto.From(m);
    }

    public async Task<AiModelDto> SetDefaultModelAsync(Guid id, CancellationToken ct = default)
    {
        var m = await LoadModel(id, ct);
        await MakeDefault(m, ct);
        await repo.SaveAsync(ct);
        return AiModelDto.From(m);
    }

    public async Task DeleteModelAsync(Guid id, CancellationToken ct = default)
    {
        repo.Remove(await LoadModel(id, ct));
        await repo.SaveAsync(ct);
    }

    /// <summary>Manda um prompt curto ao modelo para conferir URL, chave e id do modelo.</summary>
    public async Task<AiModelTestResult> TestModelAsync(Guid id, CancellationToken ct = default)
    {
        var client = await CreateClientAsync(await LoadModel(id, ct), ct);
        try
        {
            var reply = await client.CompleteAsync("Reply with only the word OK.", 16, ct);
            return new(true, $"Resposta do modelo: {reply}");
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new(false, e.Message);
        }
    }

    /// <summary>Cliente do modelo padrão (o que o worker usa para traduzir).</summary>
    public async Task<IAiClient> CreateDefaultClientAsync(CancellationToken ct = default)
    {
        var m = await repo.GetDefaultModelAsync(ct)
            ?? throw new InvalidOperationException("Nenhum modelo de IA padrão cadastrado. Cadastre uma conexão e um modelo em /ai e retome a tradução.");
        return await CreateClientAsync(m, ct);
    }

    /// <summary>
    /// Na primeira inicialização após a criação deste cadastro, transforma a configuração antiga (LmStudio:Url)
    /// em conexão + modelo padrão, para a instalação existente continuar traduzindo sem configurar nada.
    /// </summary>
    public async Task ImportLegacyLmStudioAsync(string? url, string modelId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url) || (await repo.ListConnectionsAsync(ct)).Count > 0) return;
        var c = new AiConnection("LM Studio", AiProvider.LmStudio, url, null);
        repo.Add(c);
        var m = new AiModel(c.Id, modelId, modelId);
        m.SetDefault(true);
        repo.Add(m);
        await repo.SaveAsync(ct);
    }

    async Task<IAiClient> CreateClientAsync(AiModel m, CancellationToken ct)
    {
        var c = await LoadConnection(m.ConnectionId, ct);
        var key = c.ProtectedApiKey == null ? null : secrets.Unprotect(c.ProtectedApiKey);
        return clients.Create(c.Provider, c.EffectiveBaseUrl, key, m.ModelId);
    }

    async Task MakeDefault(AiModel m, CancellationToken ct)
    {
        foreach (var other in await repo.ListModelsAsync(ct)) other.SetDefault(false);
        m.SetDefault(true);
    }

    string? Protect(string? apiKey) => string.IsNullOrWhiteSpace(apiKey) ? null : secrets.Protect(apiKey.Trim());

    async Task<AiConnection> LoadConnection(Guid id, CancellationToken ct) =>
        await repo.GetConnectionAsync(id, ct) ?? throw new NotFoundException("Conexão de IA não encontrada.");

    async Task<AiModel> LoadModel(Guid id, CancellationToken ct) =>
        await repo.GetModelAsync(id, ct) ?? throw new NotFoundException("Modelo de IA não encontrado.");
}
