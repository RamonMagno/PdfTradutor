using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Abstractions;

/// <summary>
/// Persistência de conexões e modelos de IA. SaveAsync grava tudo que foi alterado (unit of work).
/// </summary>
public interface IAiSettingsRepository
{
    Task<List<AiConnection>> ListConnectionsAsync(CancellationToken ct = default);
    Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct = default);
    Task<List<AiModel>> ListModelsAsync(CancellationToken ct = default);
    Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct = default);
    Task<AiModel?> GetDefaultModelAsync(CancellationToken ct = default);

    void Add(AiConnection connection);
    void Add(AiModel model);
    /// <summary>Remove a conexão e, em cascata, os modelos dela.</summary>
    void Remove(AiConnection connection);
    void Remove(AiModel model);

    Task SaveAsync(CancellationToken ct = default);
}
