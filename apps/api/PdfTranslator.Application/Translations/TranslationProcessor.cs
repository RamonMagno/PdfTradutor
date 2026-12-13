using System.Text.RegularExpressions;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Ai;
using PdfTranslator.Domain.Documents;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>
/// Casos de uso do processamento em segundo plano (usados pelo worker da API).
/// Cada trecho traduzido é salvo na hora, então uma tradução pausada, com erro ou interrompida continua de onde parou.
/// </summary>
public class TranslationProcessor(
    ITranslationRepository repository,
    ITranslationFiles files,
    IPdfReader pdfReader,
    IPdfWriter pdfWriter,
    AiSettingsService aiSettings)
{
    const int MaxReplyTokens = 4096;
    const int MaxContextLength = 1500;
    const int MaxTableBatchLength = 1500;
    const int LanguageSampleLength = 1500;

    /// <summary>Índice de página usado nos trechos de bookmarks que não casam com nenhum título traduzido.</summary>
    const int BookmarkPage = -1;

    public Task RequeueInterruptedAsync(CancellationToken ct) => repository.RequeueInterruptedAsync(ct);

    /// <summary>Marca a mais antiga da fila como Translating. Null se a fila está vazia (ou ela foi pausada nesse meio tempo).</summary>
    public async Task<Guid?> StartNextInQueueAsync(CancellationToken ct)
    {
        var translation = await repository.NextInQueueAsync(ct);
        if (translation == null)
        {
            return null;
        }

        translation.Start();
        try
        {
            await repository.SaveAsync(ct);
            return translation.Id;
        }
        catch (ConcurrencyConflictException)
        {
            return null;
        }
    }

    /// <summary>Traduz até o fim. Retorna false se parou antes porque o usuário pausou.</summary>
    public async Task<bool> TranslateAsync(Guid id, CancellationToken ct)
    {
        var translation = await repository.GetAsync(id, ct) ?? throw new NotFoundException("Tradução não encontrada.");
        try
        {
            var model = await aiSettings.CreateDefaultClientAsync(translation.OwnerId, ct);
            var document = pdfReader.Read(files.OriginalPath(id));
            var targetLanguage = Languages.EnglishName(translation.TargetLanguage);
            var sourceLanguage = translation.SourceLanguage ?? await DetectLanguageAsync(model, document.Pages, ct);

            translation.PrepareProcessing(sourceLanguage, document.Pages.Count);
            await repository.SaveAsync(ct);

            var job = new TranslationJob(
                translation,
                model,
                targetLanguage,
                SkipTranslation: sourceLanguage.Contains(targetLanguage, StringComparison.OrdinalIgnoreCase),
                SavedSegments: await repository.GetSegmentsAsync(id, ct),
                TranslatedTitles: []);

            if (!await TranslatePagesAsync(job, document.Pages, ct))
            {
                return false;
            }

            if (!await TranslateBookmarksAsync(job, document.Bookmarks, ct))
            {
                return false;
            }

            await files.SaveTranslatedAsync(id, pdfWriter.Write(document), ct);
            if (!await IsStillTranslatingAsync(translation, ct))
            {
                return false;
            }

            translation.Complete();
            await repository.SaveAsync(ct);
            return true;
        }
        catch (ConcurrencyConflictException)
        {
            return false; // o usuário pausou enquanto gravávamos progresso
        }
    }

    /// <summary>Grava o erro numa leitura nova (o contexto de quem falhou pode ter ficado inconsistente).</summary>
    public async Task RecordFailureAsync(Guid id, string error, CancellationToken ct)
    {
        var translation = await repository.GetAsync(id, ct);
        if (translation == null)
        {
            return;
        }

        translation.Fail(error);
        await repository.SaveAsync(ct);
    }

    /// <summary>Estado compartilhado durante a tradução de um documento.</summary>
    record TranslationJob(
        Translation Translation,
        IAiClient Model,
        string TargetLanguage,
        bool SkipTranslation,
        Dictionary<(int Page, int Index), Segment> SavedSegments,
        Dictionary<(int Page, string Norm), string> TranslatedTitles);

    /// <summary>Traduz os elementos página a página, reaproveitando os trechos já salvos. False se o usuário pausou.</summary>
    async Task<bool> TranslatePagesAsync(TranslationJob job, List<DocumentPage> pages, CancellationToken ct)
    {
        (string Source, string Translation)? previousSegment = null; // contexto para o próximo trecho

        for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var translatableElements = pages[pageIndex].Elements.Where(element => element.IsTranslatable).ToList();

            for (int elementIndex = 0; elementIndex < translatableElements.Count && !job.SkipTranslation; elementIndex++)
            {
                var element = translatableElements[elementIndex];
                var original = element.Text;
                bool isTable = element.Type == ElementType.Table;

                job.SavedSegments.TryGetValue((pageIndex, elementIndex), out var savedSegment);
                if (savedSegment != null && savedSegment.Matches(original))
                {
                    ApplyTranslation(element, original, savedSegment.Text);
                    if (!isTable)
                    {
                        previousSegment = (original, savedSegment.Text);
                    }

                    RecordTitle(job.TranslatedTitles, pageIndex, element, original, savedSegment.Text);
                    continue;
                }

                if (!await IsStillTranslatingAsync(job.Translation, ct))
                {
                    return false;
                }

                string translated = isTable
                    ? await TranslateTableAsync(job.Model, original, job.TargetLanguage, ct)
                    : await TranslateSegmentAsync(job.Model, original, job.TargetLanguage, previousSegment, ct, element.HasMarkup);

                if (!isTable)
                {
                    previousSegment = (original, translated);
                }

                ApplyTranslation(element, original, translated);
                RecordTitle(job.TranslatedTitles, pageIndex, element, original, translated);
                await SaveSegmentAsync(new Segment(job.Translation.Id, pageIndex, elementIndex, translated, original), savedSegment, ct);
            }

            job.Translation.SetTranslatedPages(pageIndex + 1);
            await repository.SaveAsync(ct);
        }

        return true;
    }

    /// <summary>
    /// Traduz os bookmarks. Um bookmark que casa com um título já traduzido da página reaproveita essa tradução;
    /// os outros viram trechos com página -1. False se o usuário pausou.
    /// </summary>
    async Task<bool> TranslateBookmarksAsync(TranslationJob job, List<DocumentBookmark> bookmarks, CancellationToken ct)
    {
        if (bookmarks.Count == 0 || job.SkipTranslation)
        {
            return true;
        }

        var allBookmarks = FlattenBookmarks(bookmarks);
        for (int bookmarkIndex = 0; bookmarkIndex < allBookmarks.Count; bookmarkIndex++)
        {
            var bookmark = allBookmarks[bookmarkIndex];
            var original = bookmark.Title;
            if (!original.Any(char.IsLetter))
            {
                continue;
            }

            if (job.TranslatedTitles.TryGetValue((bookmark.Page - 1, NormTitle(original)), out var translatedTitle))
            {
                bookmark.Title = translatedTitle;
                continue;
            }

            job.SavedSegments.TryGetValue((BookmarkPage, bookmarkIndex), out var savedSegment);
            if (savedSegment != null && savedSegment.Matches(original))
            {
                bookmark.Title = savedSegment.Text;
                continue;
            }

            if (!await IsStillTranslatingAsync(job.Translation, ct))
            {
                return false;
            }

            bookmark.Title = await TranslateSegmentAsync(job.Model, original, job.TargetLanguage, previous: null, ct);
            await SaveSegmentAsync(new Segment(job.Translation.Id, BookmarkPage, bookmarkIndex, bookmark.Title, original), savedSegment, ct);
        }

        return true;
    }

    /// <summary>Grava o trecho na hora. Se já havia um na mesma posição, o original ali mudou: substitui.</summary>
    async Task SaveSegmentAsync(Segment segment, Segment? previouslySaved, CancellationToken ct)
    {
        if (previouslySaved == null)
        {
            repository.AddSegment(segment);
        }
        else
        {
            repository.ReplaceSegment(segment);
        }

        await repository.SaveAsync(ct);
    }

    async Task<bool> IsStillTranslatingAsync(Translation translation, CancellationToken ct)
    {
        await repository.ReloadAsync(translation, ct);
        return translation.Status == TranslationStatus.Translating;
    }

    /// <summary>Coloca a tradução no elemento. Se a tradução quebrou a marcação inline, o elemento vira texto simples.</summary>
    internal static void ApplyTranslation(Element element, string original, string translated)
    {
        element.Text = translated;
        if (element.HasMarkup && !ValidInlineMarkup(original, translated))
        {
            element.DropInlineMarkup();
        }
    }

    static async Task<string> DetectLanguageAsync(IAiClient model, List<DocumentPage> pages, CancellationToken ct)
    {
        var paragraphs = pages
            .SelectMany(page => page.Elements)
            .Where(element => element.Type == ElementType.Paragraph)
            .Select(element => element.Text);

        var sample = string.Join("\n", paragraphs);
        if (sample.Length == 0)
        {
            throw new InvalidOperationException("Nenhum texto encontrado (PDF escaneado?).");
        }

        var excerpt = sample[..Math.Min(sample.Length, LanguageSampleLength)];
        var prompt = $"Identify the language of the following text. Reply with only the language name in English, one word.\n\n{excerpt}";
        var reply = await model.CompleteAsync(prompt, maxTokens: 10, ct);
        return LanguageName(reply);
    }

    // Modelos pequenos às vezes respondem "The language is English." ou "English (US)": fica a última palavra com maiúscula.
    internal static string LanguageName(string reply)
    {
        var replyWithoutParentheses = Regex.Replace(reply, @"\(.*?\)", "");
        var words = Regex.Matches(replyWithoutParentheses, @"\p{L}+").Select(match => match.Value).ToList();

        return words.LastOrDefault(word => char.IsUpper(word[0]))
            ?? words.FirstOrDefault()
            ?? reply.Trim();
    }

    /// <summary>
    /// Traduz um trecho. Só o texto vai no prompt, no formato dos modelos de tradução (hy-mt e afins traduzem tudo o que
    /// recebem, até instruções extras). O contexto vai como conversa: o trecho anterior e a tradução dele, como um turno já
    /// respondido. URLs/e-mails/código vão como marcadores ⟦n⟧. Tentativas: 1) com contexto; 2) sem contexto; 3) sem contexto
    /// nem marcadores, aceita o que vier. Passa para a próxima se um marcador sumir ou a resposta não parecer só a tradução
    /// (tamanho absurdo ou linhas a mais: o modelo repetiu o contexto).
    /// Com marcação inline, a 3ª tentativa traduz o texto sem a marcação (o modelo a quebrou nas anteriores).
    /// </summary>
    internal static async Task<string> TranslateSegmentAsync(
        IAiClient model,
        string text,
        string target,
        (string Source, string Translation)? previous,
        CancellationToken ct,
        bool hasMarkup = false)
    {
        IReadOnlyList<(string, string)>? context = null;
        if (previous is { } previousSegment && previousSegment.Source.Length + previousSegment.Translation.Length <= MaxContextLength)
        {
            context = [(Prompt(previousSegment.Source, target), previousSegment.Translation)];
        }

        var withContext = await RequestProtectedTranslationAsync(model, text, target, context, ct);
        if (IsAcceptable(text, withContext, hasMarkup))
        {
            return withContext!;
        }

        var withoutContext = await RequestProtectedTranslationAsync(model, text, target, context: null, ct);
        if (IsAcceptable(text, withoutContext, hasMarkup))
        {
            return withoutContext!;
        }

        if (hasMarkup)
        {
            var plainText = StripInlineMarkup(text);
            var plainTranslation = await RequestProtectedTranslationAsync(model, plainText, target, context: null, ct);
            return plainTranslation ?? await RequestRawTranslationAsync(model, plainText, target, ct);
        }

        return await RequestRawTranslationAsync(model, text, target, ct);
    }

    static bool IsAcceptable(string source, string? translated, bool hasMarkup) =>
        translated != null
        && Plausible(source, translated)
        && (!hasMarkup || ValidInlineMarkup(source, translated));

    /// <summary>Traduz com URLs/e-mails/código trocados por marcadores. Null se algum marcador sumiu na resposta.</summary>
    static async Task<string?> RequestProtectedTranslationAsync(
        IAiClient model,
        string text,
        string target,
        IReadOnlyList<(string, string)>? context,
        CancellationToken ct)
    {
        var (maskedText, protectedValues) = Protect(text);
        var reply = await model.CompleteAsync(Prompt(maskedText, target), MaxReplyTokens, ct, context);
        return Restore(Clean(reply, text), protectedValues);
    }

    /// <summary>Última tentativa: o texto como está, sem marcadores nem contexto; aceita o que vier.</summary>
    static async Task<string> RequestRawTranslationAsync(IAiClient model, string text, string target, CancellationToken ct)
    {
        var reply = await model.CompleteAsync(Prompt(text, target), MaxReplyTokens, ct);
        return Clean(reply, text);
    }

    internal static List<DocumentBookmark> FlattenBookmarks(List<DocumentBookmark> roots)
    {
        var flattened = new List<DocumentBookmark>();
        AddWithDescendants(roots, flattened);
        return flattened;
    }

    static void AddWithDescendants(List<DocumentBookmark> bookmarks, List<DocumentBookmark> flattened)
    {
        foreach (var bookmark in bookmarks)
        {
            flattened.Add(bookmark);
            AddWithDescendants(bookmark.Children, flattened);
        }
    }

    internal static string NormTitle(string title) =>
        Regex.Replace(StripInlineMarkup(title), @"\s+", " ").Trim().ToLowerInvariant();

    /// <summary>Guarda a tradução de títulos e links da página, para os bookmarks que apontam para eles reaproveitarem.</summary>
    internal static void RecordTitle(
        Dictionary<(int Page, string Norm), string> titles,
        int page,
        Element element,
        string original,
        string translated)
    {
        bool isHeading = element.Type is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3;
        if (isHeading || element.Link != null)
        {
            titles.TryAdd((page, NormTitle(original)), StripInlineMarkup(translated));
        }
    }

    // O prompt de tradução recomendado para o Hunyuan-MT; funciona igual nos modelos de uso geral.
    static string Prompt(string text, string target) =>
        $"Translate the following segment into {target}, without additional explanation.\n\n{text}";

    /// <summary>
    /// Tabela (uma célula por linha): as células com letras vão numeradas ("1| ...") em lotes de até ~1500 caracteres, um prompt
    /// por lote. Se a resposta não trouxer todos os números ou perder um marcador, o lote é traduzido célula por célula.
    /// </summary>
    internal static async Task<string> TranslateTableAsync(IAiClient model, string table, string target, CancellationToken ct)
    {
        var cells = table.Split('\n');

        foreach (var batch in GroupCellsIntoBatches(cells))
        {
            var numberedCells = string.Join("\n", batch.Select((cellIndex, position) => $"{position + 1}| {cells[cellIndex]}"));
            var (maskedText, protectedValues) = Protect(numberedCells);
            var reply = Restore(await model.CompleteAsync(Prompt(maskedText, target), MaxReplyTokens, ct), protectedValues);
            var translatedCells = reply == null ? null : ParseNumbered(reply, batch.Count);

            for (int position = 0; position < batch.Count; position++)
            {
                int cellIndex = batch[position];
                if (translatedCells != null)
                {
                    cells[cellIndex] = translatedCells[position];
                }
                else
                {
                    var translatedCell = await TranslateSegmentAsync(model, cells[cellIndex], target, previous: null, ct);
                    cells[cellIndex] = translatedCell.ReplaceLineEndings(" ");
                }
            }
        }

        return string.Join("\n", cells);
    }

    /// <summary>Índices das células com letras, em lotes de até MaxTableBatchLength caracteres.</summary>
    static List<List<int>> GroupCellsIntoBatches(string[] cells)
    {
        var batches = new List<List<int>>();
        int batchLength = 0;

        for (int cellIndex = 0; cellIndex < cells.Length; cellIndex++)
        {
            var cell = cells[cellIndex];
            if (!cell.Any(char.IsLetter))
            {
                continue;
            }

            if (batches.Count == 0 || batchLength + cell.Length > MaxTableBatchLength)
            {
                batches.Add([]);
                batchLength = 0;
            }

            batches[^1].Add(cellIndex);
            batchLength += cell.Length;
        }

        return batches;
    }

    /// <summary>Linhas "n| texto" → texto de 1 a count, ou null se faltar algum número.</summary>
    internal static string[]? ParseNumbered(string reply, int count)
    {
        var textByNumber = new Dictionary<int, string>();
        foreach (Match match in Regex.Matches(reply, @"^\s*(\d{1,4})\s*\|\s?(.*?)\s*$", RegexOptions.Multiline))
        {
            textByNumber.TryAdd(int.Parse(match.Groups[1].Value), match.Groups[2].Value);
        }

        var expectedNumbers = Enumerable.Range(1, count).ToList();
        if (!expectedNumbers.All(textByNumber.ContainsKey))
        {
            return null;
        }

        return expectedNumbers.Select(number => textByNumber[number]).ToArray();
    }

    // 1) Link cuja âncora já é URL/domínio/e-mail: protege [url](lnk:N) inteiro.
    // 2) Alvo lnk:N de link com texto traduzível: protege só lnk:N para o modelo traduzir a âncora.
    // 3) URL (sem a pontuação final), e-mail e `código inline`: o modelo não deve mexer.
    static readonly Regex ProtectedPattern = new(
        @"\[(?:(?:https?://|www\.)[^\]]+|[\w.-]+\.(?:com|org|net|io|dev|edu|gov|br|co|ai|app|ly|me)(?:/[^\]]*)?|[\w.+-]+@[\w-]+(?:\.[\w-]+)+)\]\(lnk:\d+\)"
        + @"|(?<=\()lnk:\d+(?=\))"
        + @"|(https?://|www\.)\S+?(?=[.,;:!?)\]]*(\s|$))"
        + @"|[\w.+-]+@[\w-]+(\.[\w-]+)+"
        + @"|`[^`\n]+`",
        RegexOptions.IgnoreCase);

    static readonly Regex InlineLinkPattern = new(@"\[([^\[\]\n]+)\]\((lnk:\d+)\)");
    static readonly Regex RawLinkTokenPattern = new(@"lnk:\d+");
    static readonly Regex BoldItalicPattern = new(@"\*\*\*([^\s*](?:[^*]*[^\s*])?)\*\*\*");
    static readonly Regex BoldPattern = new(@"\*\*([^\s*](?:[^*]*[^\s*])?)\*\*");
    static readonly Regex ItalicPattern = new(@"(?<!\*)\*([^\s*](?:[^*]*[^\s*])?)\*(?!\*)");

    // Asterisco isolado com espaço dos dois lados (como em "2 * 3") não é marcação.
    static readonly Regex ItalicMarkerPattern = new(@"(?<!\s)\*|\*(?!\s)");

    internal static string StripInlineMarkup(string text)
    {
        var plainText = InlineLinkPattern.Replace(text, "$1");
        plainText = BoldItalicPattern.Replace(plainText, "$1");
        plainText = BoldPattern.Replace(plainText, "$1");
        plainText = ItalicPattern.Replace(plainText, "$1");
        return plainText;
    }

    /// <summary>Verifica se a tradução preservou os marcadores inline (**negrito**, *itálico* e [texto](lnk:N)) de forma válida.</summary>
    internal static bool ValidInlineMarkup(string source, string translated)
    {
        // Todos os lnk:N do original devem aparecer bem formados como [texto](lnk:N), sem tokens soltos.
        var expectedLinks = RawLinkTokenPattern.Matches(source).Select(match => match.Value).Order().ToList();
        var wellFormedLinks = InlineLinkPattern.Matches(translated).Select(match => match.Groups[2].Value).Order().ToList();
        var allLinkTokens = RawLinkTokenPattern.Matches(translated).Select(match => match.Value).Order().ToList();
        if (!expectedLinks.SequenceEqual(wellFormedLinks) || !wellFormedLinks.SequenceEqual(allLinkTokens))
        {
            return false;
        }

        // Sem os links, negrito e itálico precisam estar balanceados.
        var sourceMarkers = CountEmphasisMarkers(InlineLinkPattern.Replace(source, "$1"));
        var translatedMarkers = CountEmphasisMarkers(InlineLinkPattern.Replace(translated, "$1"));

        bool isBalanced = translatedMarkers.BoldItalic % 2 == 0
            && translatedMarkers.Bold % 2 == 0
            && translatedMarkers.Italic % 2 == 0;
        if (!isBalanced)
        {
            return false;
        }

        // Ênfase do original não pode sumir (***texto*** pode cobrir tanto negrito quanto itálico).
        bool translatedHasBoldItalic = translatedMarkers.BoldItalic > 0;
        if (sourceMarkers.BoldItalic > 0 && !translatedHasBoldItalic && translatedMarkers.Bold == 0)
        {
            return false;
        }

        if (sourceMarkers.Bold > 0 && translatedMarkers.Bold == 0 && !translatedHasBoldItalic)
        {
            return false;
        }

        if (sourceMarkers.Italic > 0 && translatedMarkers.Italic == 0 && !translatedHasBoldItalic)
        {
            return false;
        }

        return true;
    }

    /// <summary>Quantos marcadores ***, ** e * o texto tem.</summary>
    static (int BoldItalic, int Bold, int Italic) CountEmphasisMarkers(string text)
    {
        int boldItalicCount = Regex.Matches(text, @"\*\*\*").Count;
        var remaining = text.Replace("***", "");

        int boldCount = Regex.Matches(remaining, @"\*\*").Count;
        remaining = remaining.Replace("**", "");

        int italicCount = ItalicMarkerPattern.Matches(remaining).Count;
        return (boldItalicCount, boldCount, italicCount);
    }

    internal static (string Masked, List<string> Kept) Protect(string text)
    {
        var protectedValues = new List<string>();
        var maskedText = ProtectedPattern.Replace(text, match =>
        {
            protectedValues.Add(match.Value);
            return $"⟦{protectedValues.Count}⟧";
        });
        return (maskedText, protectedValues);
    }

    /// <summary>Null se algum marcador sumiu na resposta.</summary>
    internal static string? Restore(string reply, List<string> protectedValues)
    {
        for (int number = 1; number <= protectedValues.Count; number++)
        {
            var marker = $"⟦{number}⟧";
            if (!reply.Contains(marker))
            {
                return null;
            }

            reply = reply.Replace(marker, protectedValues[number - 1]);
        }

        return reply;
    }

    // Tira o que modelos costumam acrescentar: "Here is the translation:" na primeira linha e aspas em volta de tudo.
    internal static string Clean(string reply, string source)
    {
        var cleaned = reply.Trim();

        int firstLineEnd = cleaned.IndexOf('\n');
        bool hasShortFirstLine = firstLineEnd > 0 && firstLineEnd < 60;
        bool firstLineIsIntroduction = hasShortFirstLine && cleaned[..firstLineEnd].TrimEnd().EndsWith(':');
        bool sourceStartsWithIntroduction = source.Split('\n')[0].TrimEnd().EndsWith(':');
        if (firstLineIsIntroduction && !sourceStartsWithIntroduction)
        {
            cleaned = cleaned[(firstLineEnd + 1)..].Trim();
        }

        bool isWrappedInQuotes = cleaned.Length > 1 && cleaned[0] is '"' or '“' && cleaned[^1] is '"' or '”';
        var trimmedSource = source.TrimStart();
        bool sourceStartsWithQuote = trimmedSource.StartsWith('"') || trimmedSource.StartsWith('“');
        if (isWrappedInQuotes && !sourceStartsWithQuote)
        {
            cleaned = cleaned[1..^1].Trim();
        }

        return cleaned;
    }

    // Parece só a tradução? Tamanho razoável (texto de 40+ caracteres) e no máximo uma linha a mais que o original
    // (linhas a mais = o modelo repetiu o contexto ou acrescentou comentário).
    static bool Plausible(string source, string translated)
    {
        bool hasFewExtraLines = CountNonEmptyLines(translated) <= CountNonEmptyLines(source) + 1;
        if (!hasFewExtraLines)
        {
            return false;
        }

        if (source.Length < 40)
        {
            return true;
        }

        return translated.Length >= source.Length * 0.3 && translated.Length <= source.Length * 3;
    }

    static int CountNonEmptyLines(string text) =>
        text.Split('\n').Count(line => line.Trim().Length > 0);
}
