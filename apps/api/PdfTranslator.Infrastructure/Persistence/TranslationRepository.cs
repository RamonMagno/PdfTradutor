using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Infrastructure.Persistence;

public class TranslationRepository(AppDbContext dbContext) : ITranslationRepository
{
    public Task<Translation?> GetAsync(Guid id, CancellationToken ct) =>
        dbContext.Translations.FirstOrDefaultAsync(translation => translation.Id == id, ct);

    public Task<List<Translation>> ListAsync(
        string ownerId,
        TranslationFilter filter,
        TranslationCursor? after,
        int count,
        CancellationToken ct)
    {
        var query = Filtered(ownerId, filter);
        if (after != null)
        {
            var afterCreatedAt = after.CreatedAt;
            var afterId = after.Id;
            query = query.Where(translation =>
                translation.CreatedAt < afterCreatedAt
                || (translation.CreatedAt == afterCreatedAt && translation.Id.CompareTo(afterId) < 0));
        }

        return query
            .OrderByDescending(translation => translation.CreatedAt)
            .ThenByDescending(translation => translation.Id)
            .Take(count)
            .ToListAsync(ct);
    }

    public async Task<Dictionary<TranslationStatus, int>> CountByStatusAsync(string ownerId, TranslationFilter filter, CancellationToken ct)
    {
        var counts = await Filtered(ownerId, filter)
            .GroupBy(translation => translation.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(ct);

        return counts.ToDictionary(item => item.Status, item => item.Count);
    }

    // Cada palavra da busca precisa casar (E): no nome do arquivo, sem acento e sem diferenciar maiúsculas (unaccent + ILIKE),
    // ou, se for um idioma, no idioma de origem ou de destino.
    IQueryable<Translation> Filtered(string ownerId, TranslationFilter filter)
    {
        var query = dbContext.Translations
            .AsNoTracking()
            .Where(translation => translation.OwnerId == ownerId);

        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses.ToList();
            query = query.Where(translation => statuses.Contains(translation.Status));
        }

        if (filter.TargetLanguage is { } targetLanguage)
        {
            query = query.Where(translation => translation.TargetLanguage == targetLanguage);
        }

        foreach (var term in filter.Terms)
        {
            var likePattern = $"%{EscapeLike(term.Text)}%";
            string? termSourceLanguage = term.SourceLanguage;
            string? termTargetLanguage = term.TargetLanguage;

            query = query.Where(translation =>
                EF.Functions.ILike(EF.Functions.Unaccent(translation.FileName), likePattern, "\\")
                || (termSourceLanguage != null && translation.SourceLanguage == termSourceLanguage)
                || (termTargetLanguage != null && translation.TargetLanguage == termTargetLanguage));
        }

        return query;
    }

    static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public Task<Translation?> NextInQueueAsync(CancellationToken ct) =>
        dbContext.Translations
            .Where(translation => translation.Status == TranslationStatus.Queued)
            .OrderBy(translation => translation.PrioritizedAt == null)
            .ThenByDescending(translation => translation.PrioritizedAt)
            .ThenBy(translation => translation.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<List<Guid>> TranslatingIdsAsync(CancellationToken ct) =>
        dbContext.Translations
            .Where(translation => translation.Status == TranslationStatus.Translating)
            .Select(translation => translation.Id)
            .ToListAsync(ct);

    // Operação em massa de recuperação na inicialização; dispensa carregar cada entidade.
    public Task RequeueInterruptedAsync(CancellationToken ct) =>
        dbContext.Translations
            .Where(translation => translation.Status == TranslationStatus.Translating)
            .ExecuteUpdateAsync(setters => setters.SetProperty(translation => translation.Status, TranslationStatus.Queued), ct);

    public Task AdoptOrphansAsync(string ownerId, CancellationToken ct) =>
        dbContext.Translations
            .Where(translation => translation.OwnerId == "")
            .ExecuteUpdateAsync(setters => setters.SetProperty(translation => translation.OwnerId, ownerId), ct);

    public Task ReloadAsync(Translation translation, CancellationToken ct) => dbContext.Entry(translation).ReloadAsync(ct);

    public Task<Dictionary<(int Page, int Index), Segment>> GetSegmentsAsync(Guid translationId, CancellationToken ct) =>
        dbContext.Segments
            .AsNoTracking()
            .Where(segment => segment.TranslationId == translationId)
            .ToDictionaryAsync(segment => (segment.Page, segment.Index), ct);

    public void Add(Translation translation) => dbContext.Translations.Add(translation);

    public void AddSegment(Segment segment) => dbContext.Segments.Add(segment);

    // Os trechos lidos acima não são rastreados: Update vira UPDATE pela chave.
    public void ReplaceSegment(Segment segment) => dbContext.Segments.Update(segment);

    public void Remove(Translation translation) => dbContext.Translations.Remove(translation);

    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(exception);
        }
    }
}
