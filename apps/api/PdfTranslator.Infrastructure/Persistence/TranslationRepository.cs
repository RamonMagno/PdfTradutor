using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Infrastructure.Persistence;

public class TranslationRepository(AppDbContext db) : ITranslationRepository
{
    public Task<Translation?> GetAsync(Guid id, CancellationToken ct) => db.Translations.FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<List<Translation>> ListAsync(TranslationFilter filter, TranslationCursor? after, int count, CancellationToken ct)
    {
        var q = Filtered(filter);
        if (after is { CreatedAt: var at, Id: var id })
            q = q.Where(t => t.CreatedAt < at || (t.CreatedAt == at && t.Id.CompareTo(id) < 0));
        return q.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).Take(count).ToListAsync(ct);
    }

    public async Task<Dictionary<TranslationStatus, int>> CountByStatusAsync(TranslationFilter filter, CancellationToken ct) =>
        (await Filtered(filter).GroupBy(t => t.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Count);

    // Cada palavra da busca precisa casar (E): no nome do arquivo, sem acento e sem diferenciar maiúsculas (unaccent + ILIKE),
    // ou, se for um idioma, no idioma de origem ou de destino.
    IQueryable<Translation> Filtered(TranslationFilter f)
    {
        var q = db.Translations.AsNoTracking();
        if (f.Statuses.Count > 0)
        {
            var statuses = f.Statuses.ToList();
            q = q.Where(t => statuses.Contains(t.Status));
        }
        if (f.TargetLanguage is { } lang) q = q.Where(t => t.TargetLanguage == lang);
        foreach (var term in f.Terms)
        {
            var pattern = $"%{EscapeLike(term.Text)}%";
            string? source = term.SourceLanguage, target = term.TargetLanguage;
            q = q.Where(t => EF.Functions.ILike(EF.Functions.Unaccent(t.FileName), pattern, "\\")
                || (source != null && t.SourceLanguage == source)
                || (target != null && t.TargetLanguage == target));
        }
        return q;
    }

    static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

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
