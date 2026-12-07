using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Infrastructure.Persistence;

public class TranslationRepository(AppDbContext db) : ITranslationRepository
{
    public Task<Translation?> GetAsync(Guid id, CancellationToken ct) => db.Translations.FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<List<Translation>> ListAsync(TranslationCursor? after, int count, CancellationToken ct)
    {
        var q = db.Translations.AsNoTracking();
        if (after is { CreatedAt: var at, Id: var id })
            q = q.Where(t => t.CreatedAt < at || (t.CreatedAt == at && t.Id.CompareTo(id) < 0));
        return q.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).Take(count).ToListAsync(ct);
    }

    public Task<Translation?> NextInQueueAsync(CancellationToken ct) =>
        db.Translations.Where(t => t.Status == TranslationStatus.Queued).OrderBy(t => t.CreatedAt).FirstOrDefaultAsync(ct);

    // Operação em massa de recuperação na inicialização; dispensa carregar cada entidade.
    public Task RequeueInterruptedAsync(CancellationToken ct) =>
        db.Translations.Where(t => t.Status == TranslationStatus.Translating)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TranslationStatus.Queued), ct);

    public Task ReloadAsync(Translation translation, CancellationToken ct) => db.Entry(translation).ReloadAsync(ct);

    public Task<Dictionary<(int Page, int Index), Segment>> GetSegmentsAsync(Guid translationId, CancellationToken ct) =>
        db.Segments.AsNoTracking().Where(s => s.TranslationId == translationId).ToDictionaryAsync(s => (s.Page, s.Index), ct);

    public void Add(Translation translation) => db.Translations.Add(translation);
    public void AddSegment(Segment segment) => db.Segments.Add(segment);
    public void ReplaceSegment(Segment segment) => db.Segments.Update(segment); // os lidos acima não são rastreados: Update vira UPDATE pela chave
    public void Remove(Translation translation) => db.Translations.Remove(translation);

    public async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException e) { throw new ConcurrencyConflictException(e); }
    }
}
