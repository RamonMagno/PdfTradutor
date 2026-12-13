using System.Text;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Documents;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>Casos de uso disparados pelo usuário (endpoints HTTP). Cada usuário só vê e mexe nas próprias traduções.</summary>
public class TranslationService(
    ITranslationRepository repository,
    ITranslationFiles files,
    IPdfReader pdfReader,
    IPdfWriter pdfWriter,
    ICurrentUser currentUser)
{
    const string PdfSignature = "%PDF-";
    const int DefaultPageSize = 20;
    const int MaxPageSize = 100;
    const int MaxSaveAttempts = 3;

    /// <param name="pdf">Precisa permitir Seek: o cabeçalho é lido para validar e depois o arquivo é gravado inteiro.</param>
    /// <param name="languageOption">1 = Português, 2 = Inglês, 3 = Espanhol.</param>
    public async Task<TranslationDto> UploadAsync(Stream pdf, string fileName, int languageOption, CancellationToken ct = default)
    {
        var targetLanguage = Languages.CodeFromOption(languageOption)
            ?? throw new InvalidInputException("idioma deve ser 1 (Português), 2 (Inglês) ou 3 (Espanhol).");

        if (!await StartsWithPdfSignatureAsync(pdf, ct))
        {
            throw new InvalidInputException("O arquivo não é um PDF.");
        }

        pdf.Seek(0, SeekOrigin.Begin);

        var translation = new Translation(currentUser.Id, Path.GetFileName(fileName), targetLanguage);
        await files.SaveOriginalAsync(translation.Id, pdf, ct);
        repository.Add(translation);
        await repository.SaveAsync(ct);
        return TranslationDto.From(translation);
    }

    /// <summary>Paginação por cursor: mais recentes primeiro; Next é null na última página. O cursor vale para o mesmo filtro.</summary>
    public async Task<TranslationPage> ListAsync(string? cursor, int? limit, TranslationFilter? filter = null, CancellationToken ct = default)
    {
        int pageSize = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);

        TranslationCursor? after = null;
        if (cursor != null)
        {
            after = TranslationCursor.Parse(cursor) ?? throw new InvalidInputException("cursor inválido.");
        }

        // Pede 1 a mais só para saber se existe próxima página.
        var items = await repository.ListAsync(currentUser.Id, filter ?? TranslationFilter.None, after, pageSize + 1, ct);
        bool hasNextPage = items.Count > pageSize;
        string? nextCursor = hasNextPage ? TranslationCursor.From(items[pageSize - 1]).ToString() : null;

        return new(items.Take(pageSize).Select(TranslationDto.From), nextCursor);
    }

    /// <summary>Contagem por status. O filtro de status é ignorado: o cabeçalho mostra quantas há em cada um.</summary>
    public async Task<TranslationSummary> SummaryAsync(TranslationFilter filter, CancellationToken ct = default)
    {
        var countsByStatus = await repository.CountByStatusAsync(currentUser.Id, filter with { Statuses = [] }, ct);
        var countsByStatusName = Enum.GetValues<TranslationStatus>()
            .ToDictionary(StatusNames.Of, status => countsByStatus.GetValueOrDefault(status));
        return new(countsByStatusName.Values.Sum(), countsByStatusName);
    }

    public async Task<TranslationDto> GetAsync(Guid id, CancellationToken ct = default) =>
        TranslationDto.From(await LoadAsync(id, ct));

    public Task<TranslationDto> PauseAsync(Guid id, CancellationToken ct = default) =>
        ChangeStatusAsync(id, translation => translation.Pause(), ct);

    public Task<TranslationDto> ResumeAsync(Guid id, CancellationToken ct = default) =>
        ChangeStatusAsync(id, translation => translation.Resume(), ct);

    /// <summary>
    /// "Iniciar agora": a tradução da fila passa à frente e a que está em andamento, se for do mesmo usuário, é pausada.
    /// O worker solta a pausada ao terminar o trecho atual e pega esta em seguida. A de outro usuário não é pausada:
    /// a fila é uma só (o modelo local só aguenta uma tradução), então esta entra logo depois dela.
    /// </summary>
    public async Task<TranslationDto> StartNowAsync(Guid id, CancellationToken ct = default)
    {
        var prioritized = await ChangeStatusAsync(id, translation => translation.Prioritize(), ct);

        foreach (var runningId in await repository.TranslatingIdsAsync(ct))
        {
            try
            {
                await ChangeStatusAsync(runningId, translation => translation.Pause(), ct);
            }
            catch (DomainException)
            {
                // Terminou ou falhou enquanto isso: não há mais o que pausar.
            }
            catch (NotFoundException)
            {
                // É de outro usuário (ou foi apagada): não pausa.
            }
        }

        return prioritized;
    }

    /// <summary>
    /// shortcut: o primeiro usuário que entra fica com as traduções de antes do login (sem dono);
    /// remover quando não houver mais instalação antiga.
    /// </summary>
    public Task AdoptOrphansAsync(string ownerId, CancellationToken ct = default) =>
        repository.AdoptOrphansAsync(ownerId, ct);

    /// <summary>Apaga a tradução, seus trechos e a pasta de arquivos. Em andamento, precisa pausar antes (o worker está usando).</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var translation = await LoadAsync(id, ct);
        if (translation.Status == TranslationStatus.Translating)
        {
            throw new DomainException("Pause a tradução antes de excluir.");
        }

        repository.Remove(translation);
        try
        {
            await repository.SaveAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            throw new DomainException("A tradução acabou de mudar (o worker pode tê-la iniciado). Pause e tente de novo.");
        }

        files.Delete(id);
    }

    /// <summary>O PDF completo se já concluiu; senão uma prévia só com as páginas já traduzidas.</summary>
    public async Task<PdfDownload> DownloadPdfAsync(Guid id, CancellationToken ct = default)
    {
        var translation = await LoadAsync(id, ct);
        var baseName = $"{Path.GetFileNameWithoutExtension(translation.FileName)}.{translation.TargetLanguage}";

        if (translation.Status == TranslationStatus.Completed)
        {
            return new(files.OpenTranslated(id), $"{baseName}.pdf");
        }

        if (translation.TranslatedPages == 0)
        {
            throw new DomainException($"Nenhuma página traduzida ainda (status: {StatusNames.Of(translation.Status)}).");
        }

        var partialPdf = await BuildPartialPdfAsync(translation, ct);
        var partialName = $"{baseName}.parcial-{translation.TranslatedPages}de{translation.TotalPages}.pdf";
        return new(new MemoryStream(partialPdf), partialName);
    }

    /// <summary>Capa (primeira página do original) para o cartão da lista.</summary>
    public async Task<Stream> CoverAsync(Guid id, CancellationToken ct = default)
    {
        await LoadAsync(id, ct); // 404 se a tradução não existe
        return files.OpenCover(id);
    }

    /// <summary>
    /// Monta um PDF só com as páginas já traduzidas. Usa a mesma chave (página, índice entre os elementos traduzíveis)
    /// que o TranslationProcessor usa ao salvar. Trecho cujo original mudou (leitor de PDF novo) fica no original
    /// até o worker traduzir de novo.
    /// </summary>
    async Task<byte[]> BuildPartialPdfAsync(Translation translation, CancellationToken ct)
    {
        var document = pdfReader.Read(files.OriginalPath(translation.Id));
        var translatedPages = document.Pages.Take(translation.TranslatedPages).ToList();
        var savedSegments = await repository.GetSegmentsAsync(translation.Id, ct);
        var translatedTitles = new Dictionary<(int Page, string Norm), string>();

        for (int pageIndex = 0; pageIndex < translatedPages.Count; pageIndex++)
        {
            var translatableElements = translatedPages[pageIndex].Elements.Where(element => element.IsTranslatable).ToList();
            for (int elementIndex = 0; elementIndex < translatableElements.Count; elementIndex++)
            {
                var element = translatableElements[elementIndex];
                var original = element.Text;
                if (!savedSegments.TryGetValue((pageIndex, elementIndex), out var segment) || !segment.Matches(original))
                {
                    continue;
                }

                TranslationProcessor.ApplyTranslation(element, original, segment.Text);
                TranslationProcessor.RecordTitle(translatedTitles, pageIndex, element, original, segment.Text);
            }
        }

        var allBookmarks = TranslationProcessor.FlattenBookmarks(document.Bookmarks);
        for (int bookmarkIndex = 0; bookmarkIndex < allBookmarks.Count; bookmarkIndex++)
        {
            var bookmark = allBookmarks[bookmarkIndex];
            var titleKey = (bookmark.Page - 1, TranslationProcessor.NormTitle(bookmark.Title));

            if (translatedTitles.TryGetValue(titleKey, out var translatedTitle))
            {
                bookmark.Title = translatedTitle;
            }
            else if (savedSegments.TryGetValue((-1, bookmarkIndex), out var segment) && segment.Matches(bookmark.Title))
            {
                bookmark.Title = segment.Text;
            }
        }

        var bookmarksInRange = KeepBookmarksUpToPage(document.Bookmarks, translatedPages.Count);
        return pdfWriter.Write(new DocumentContent(translatedPages, bookmarksInRange));
    }

    static List<DocumentBookmark> KeepBookmarksUpToPage(List<DocumentBookmark> bookmarks, int lastPage) =>
        bookmarks
            .Where(bookmark => bookmark.Page >= 1 && bookmark.Page <= lastPage)
            .Select(bookmark => bookmark with { Children = KeepBookmarksUpToPage(bookmark.Children, lastPage) })
            .ToList();

    static async Task<bool> StartsWithPdfSignatureAsync(Stream pdf, CancellationToken ct)
    {
        var header = new byte[PdfSignature.Length];
        int bytesRead = await pdf.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        return bytesRead == header.Length && Encoding.ASCII.GetString(header) == PdfSignature;
    }

    // A de outro usuário também dá 404, para não revelar que existe.
    async Task<Translation> LoadAsync(Guid id, CancellationToken ct)
    {
        var translation = await repository.GetAsync(id, ct);
        if (translation == null || translation.OwnerId != currentUser.Id)
        {
            throw new NotFoundException("Tradução não encontrada.");
        }

        return translation;
    }

    // O worker grava progresso na mesma linha; se colidir, relê e tenta de novo.
    async Task<TranslationDto> ChangeStatusAsync(Guid id, Action<Translation> changeStatus, CancellationToken ct)
    {
        var translation = await LoadAsync(id, ct);
        for (int attempt = 1; ; attempt++)
        {
            changeStatus(translation);
            try
            {
                await repository.SaveAsync(ct);
                return TranslationDto.From(translation);
            }
            catch (ConcurrencyConflictException) when (attempt < MaxSaveAttempts)
            {
                await repository.ReloadAsync(translation, ct);
            }
        }
    }
}
