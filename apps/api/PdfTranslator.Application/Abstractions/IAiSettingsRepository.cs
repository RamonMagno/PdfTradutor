using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Abstractions;

/// <summary>
/// Persistência de conexões e modelos de IA. SaveAsync grava tudo que foi alterado (unit of work).
/// As listas são de um dono; Get* por id não filtram, quem chama confere o OwnerId.
/// </summary>
public interface IAiSettingsRepository
{
    Task<List<AiConnection>> ListConnectionsAsync(string ownerId, CancellationToken ct = default);
    Task<bool> AnyConnectionAsync(CancellationToken ct = default);
    Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct = default);
    Task<List<AiModel>> ListModelsAsync(string ownerId, CancellationToken ct = default);
    Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct = default);
    Task<AiModel?> GetDefaultModelAsync(string ownerId, CancellationToken ct = default);

    /// <summary>Passa para o dono todas as conexões e modelos sem dono (de antes do login existir).</summary>
    Task AdoptOrphansAsync(string ownerId, CancellationToken ct = default);

    void Add(AiConnection connection);
    void Add(AiModel model);
    /// <summary>Remove a conexão e, em cascata, os modelos dela.</summary>
    void Remove(AiConnection connection);
    void Remove(AiModel model);

    Task SaveAsync(CancellationToken ct = default);
}
