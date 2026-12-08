using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>Casos de uso disparados pelo usuário (endpoints HTTP).</summary>
public class TranslationService(ITranslationRepository repo, ITranslationFiles files, IPdfReader reader, IPdfWriter writer)
{
    /// <param name="pdf">Precisa permitir Seek: o cabeçalho é lido para validar e depois o arquivo é gravado inteiro.</param>
    /// <param name="languageOption">1 = Português, 2 = Inglês, 3 = Espanhol.</param>
    public async Task<TranslationDto> UploadAsync(Stream pdf, string fileName, int languageOption, CancellationToken ct = default)
    {
        var target = Languages.CodeFromOption(languageOption) ?? throw new InvalidInputException("idioma deve ser 1 (Português), 2 (Inglês) ou 3 (Espanhol).");
        var header = new byte[5];
        var read = await pdf.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        if (read < 5 || System.Text.Encoding.ASCII.GetString(header) != "%PDF-") throw new InvalidInputException("O arquivo não é um PDF.");
        pdf.Seek(0, SeekOrigin.Begin);

        var t = new Translation(Path.GetFileName(fileName), target);
        await files.SaveOriginalAsync(t.Id, pdf, ct);
        repo.Add(t);
        await repo.SaveAsync(ct);
        return TranslationDto.From(t);
    }

    /// <summary>Paginação por cursor: mais recentes primeiro; Next é null na última página. O cursor vale para o mesmo filtro.</summary>
    public async Task<TranslationPage> ListAsync(string? cursor, int? limit, TranslationFilter? filter = null, CancellationToken ct = default)
    {
        var n = Math.Clamp(limit ?? 20, 1, 100);
        TranslationCursor? after = null;
        if (cursor != null) after = TranslationCursor.Parse(cursor) ?? throw new InvalidInputException("cursor inválido.");

        var items = await repo.ListAsync(filter ?? TranslationFilter.None, after, n + 1, ct); // 1 a mais só para saber se existe próxima página
        var next = items.Count > n ? TranslationCursor.From(items[n - 1]).ToString() : null;
        return new(items.Take(n).Select(TranslationDto.From), next);
    }

    /// <summary>Contagem por status. O filtro de status é ignorado: o cabeçalho mostra quantas há em cada um.</summary>
    public async Task<TranslationSummary> SummaryAsync(TranslationFilter filter, CancellationToken ct = default)
    {
        var counts = await repo.CountByStatusAsync(filter with { Statuses = [] }, ct);
        var byStatus = Enum.GetValues<TranslationStatus>().ToDictionary(StatusNames.Of, s => counts.GetValueOrDefault(s));
        return new(byStatus.Values.Sum(), byStatus);
    }

    public async Task<TranslationDto> GetAsync(Guid id, CancellationToken ct = default) => TranslationDto.From(await Load(id, ct));

    public Task<TranslationDto> PauseAsync(Guid id, CancellationToken ct = default) => Change(id, t => t.Pause(), ct);

    public Task<TranslationDto> ResumeAsync(Guid id, CancellationToken ct = default) => Change(id, t => t.Resume(), ct);

    /// <summary>Apaga a tradução, seus trechos e a pasta de arquivos. Em andamento, precisa pausar antes (o worker está usando).</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var t = await Load(id, ct);
        if (t.Status == TranslationStatus.Translating) throw new DomainException("Pause a tradução antes de excluir.");
        repo.Remove(t);
        try { await repo.SaveAsync(ct); }
        catch (ConcurrencyConflictException) { throw new DomainException("A tradução acabou de mudar (o worker pode tê-la iniciado). Pause e tente de novo."); }
        files.Delete(id);
    }

    /// <summary>O PDF completo se já concluiu; senão uma prévia só com as páginas já traduzidas.</summary>
    public async Task<PdfDownload> DownloadPdfAsync(Guid id, CancellationToken ct = default)
    {
        var t = await Load(id, ct);
        var name = $"{Path.GetFileNameWithoutExtension(t.FileName)}.{t.TargetLanguage}";
        if (t.Status == TranslationStatus.Completed) return new(files.OpenTranslated(id), $"{name}.pdf");
        if (t.TranslatedPages == 0) throw new DomainException($"Nenhuma página traduzida ainda (status: {StatusNames.Of(t.Status)}).");

        // Mesma chave (página, índice entre os elementos traduzíveis) usada pelo TranslationProcessor ao salvar.
        // Trecho cujo original mudou (leitor de PDF novo) fica no original até o worker traduzir de novo.
        var doc = reader.Read(files.OriginalPath(id));
        var pages = doc.Pages.Take(t.TranslatedPages).ToList();
        var done = await repo.GetSegmentsAsync(id, ct);
        var titles = new Dictionary<(int Page, string Norm), string>();
        for (int p = 0; p < pages.Count; p++)
        {
            var texts = pages[p].Elements.Where(e => e.IsTranslatable).ToList();
            for (int i = 0; i < texts.Count; i++)
            {
                var el = texts[i];
                var orig = el.Text;
                if (done.TryGetValue((p, i), out var s) && s.Matches(orig))
                {
                    el.Text = s.Text;
                    if (el.HasMarkup && !TranslationProcessor.ValidInlineMarkup(orig, s.Text)) { el.HasMarkup = false; el.InlineLinks = null; }
                    TranslationProcessor.RecordTitle(titles, p, el, orig, s.Text);
                }
            }
        }
        var flat = TranslationProcessor.FlattenBookmarks(doc.Bookmarks);
        for (int idx = 0; idx < flat.Count; idx++)
        {
            var bm = flat[idx];
            if (titles.TryGetValue((bm.Page - 1, TranslationProcessor.NormTitle(bm.Title)), out var matched)) bm.Title = matched;
            else if (done.TryGetValue((-1, idx), out var s) && s.Matches(bm.Title)) bm.Title = s.Text;
        }
        List<Domain.Documents.DocumentBookmark> FilterBookmarks(List<Domain.Documents.DocumentBookmark> nodes) =>
            [.. nodes.Where(n => n.Page >= 1 && n.Page <= pages.Count).Select(n => n with { Children = FilterBookmarks(n.Children) })];
        return new(new MemoryStream(writer.Write(new(pages, FilterBookmarks(doc.Bookmarks)))), $"{name}.parcial-{t.TranslatedPages}de{t.TotalPages}.pdf");
    }

    /// <summary>Capa (primeira página do original) para o cartão da lista.</summary>
    public async Task<Stream> CoverAsync(Guid id, CancellationToken ct = default)
    {
        await Load(id, ct); // 404 se a tradução não existe
        return files.OpenCover(id);
    }

    async Task<Translation> Load(Guid id, CancellationToken ct) =>
        await repo.GetAsync(id, ct) ?? throw new NotFoundException("Tradução não encontrada.");

    // O worker grava progresso na mesma linha; se colidir, relê e tenta de novo.
    async Task<TranslationDto> Change(Guid id, Action<Translation> action, CancellationToken ct)
    {
        var t = await Load(id, ct);
        for (int attempt = 1; ; attempt++)
        {
            action(t);
            try { await repo.SaveAsync(ct); return TranslationDto.From(t); }
            catch (ConcurrencyConflictException) when (attempt < 3) { await repo.ReloadAsync(t, ct); }
        }
    }
}
