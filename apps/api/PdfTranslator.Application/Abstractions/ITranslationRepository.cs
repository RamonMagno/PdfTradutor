using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Abstractions;

/// <summary>Persistência de traduções e seus trechos. SaveAsync grava tudo que foi alterado/adicionado (unit of work).</summary>
public interface ITranslationRepository
{
    Task<Translation?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Do dono, mais recentes primeiro, só as que passam no filtro, começando depois do cursor (se houver).</summary>
    Task<List<Translation>> ListAsync(
        string ownerId,
        TranslationFilter filter,
        TranslationCursor? after,
        int count,
        CancellationToken ct = default);

    /// <summary>Quantas traduções do dono passam no filtro, por status.</summary>
    Task<Dictionary<TranslationStatus, int>> CountByStatusAsync(string ownerId, TranslationFilter filter, CancellationToken ct = default);

    /// <summary>Passa para o dono todas as traduções sem dono (de antes do login existir).</summary>
    Task AdoptOrphansAsync(string ownerId, CancellationToken ct = default);

    /// <summary>A próxima com status Queued: primeiro a priorizada mais recentemente, depois a mais antiga.</summary>
    Task<Translation?> NextInQueueAsync(CancellationToken ct = default);

    /// <summary>Ids das traduções em andamento (normalmente uma só).</summary>
    Task<List<Guid>> TranslatingIdsAsync(CancellationToken ct = default);

    /// <summary>Traduções que ficaram em Translating (a API caiu no meio) voltam para Queued.</summary>
    Task RequeueInterruptedAsync(CancellationToken ct = default);

    /// <summary>Relê do banco o estado atual (ex.: para ver se o usuário pausou).</summary>
    Task ReloadAsync(Translation translation, CancellationToken ct = default);

    Task<Dictionary<(int Page, int Index), Segment>> GetSegmentsAsync(Guid translationId, CancellationToken ct = default);

    void Add(Translation translation);
    void AddSegment(Segment segment);

    /// <summary>Substitui um trecho que já existe com a mesma chave (o original naquela posição mudou).</summary>
    void ReplaceSegment(Segment segment);

    /// <summary>Os trechos saem junto (cascade no banco).</summary>
    void Remove(Translation translation);

    /// <exception cref="ConcurrencyConflictException">A tradução foi alterada por outro processo desde que foi lida.</exception>
    Task SaveAsync(CancellationToken ct = default);
}
