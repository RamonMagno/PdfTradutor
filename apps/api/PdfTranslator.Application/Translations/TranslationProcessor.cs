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
public class TranslationProcessor(ITranslationRepository repo, ITranslationFiles files, IPdfReader reader, IPdfWriter writer, AiSettingsService ai)
{
    public Task RequeueInterruptedAsync(CancellationToken ct) => repo.RequeueInterruptedAsync(ct);

    /// <summary>Marca a mais antiga da fila como Translating. Null se a fila está vazia (ou ela foi pausada nesse meio tempo).</summary>
    public async Task<Guid?> StartNextInQueueAsync(CancellationToken ct)
    {
        var t = await repo.NextInQueueAsync(ct);
        if (t == null) return null;
        t.Start();
        try { await repo.SaveAsync(ct); return t.Id; }
        catch (ConcurrencyConflictException) { return null; }
    }

    /// <summary>Traduz até o fim. Retorna false se parou antes porque o usuário pausou.</summary>
    public async Task<bool> TranslateAsync(Guid id, CancellationToken ct)
    {
        var t = await repo.GetAsync(id, ct) ?? throw new NotFoundException("Tradução não encontrada.");
        try
        {
            var model = await ai.CreateDefaultClientAsync(ct);
            var doc = reader.Read(files.OriginalPath(id));
            var pages = doc.Pages;
            var target = Languages.EnglishName(t.TargetLanguage);
            var source = t.SourceLanguage ?? await DetectLanguageAsync(model, pages, ct);
            t.PrepareProcessing(source, pages.Count);
            await repo.SaveAsync(ct);
            bool sameLanguage = source.Contains(target, StringComparison.OrdinalIgnoreCase);

            var done = await repo.GetSegmentsAsync(id, ct);
            var translatedTitles = new Dictionary<(int Page, string Norm), string>();
            (string Source, string Translation)? previous = null; // último trecho: contexto para o próximo
            for (int p = 0; p < pages.Count; p++)
            {
                var texts = pages[p].Elements.Where(e => e.IsTranslatable).ToList();
                for (int i = 0; i < texts.Count && !sameLanguage; i++)
                {
                    var el = texts[i];
                    var original = el.Text;
                    if (done.TryGetValue((p, i), out var saved) && saved.Matches(original))
                    {
                        el.Text = saved.Text;
                        if (el.HasMarkup && !ValidInlineMarkup(original, saved.Text)) { el.HasMarkup = false; el.InlineLinks = null; }
                        if (el.Type != ElementType.Table) previous = (original, saved.Text);
                        RecordTitle(translatedTitles, p, el, original, saved.Text);
                        continue;
                    }
                    if (!await StillTranslating(t, ct)) return false;
                    if (el.Type == ElementType.Table) el.Text = await TranslateTableAsync(model, original, target, ct);
                    else previous = (original, el.Text = await TranslateSegmentAsync(model, original, target, previous, ct, el.HasMarkup));
                    if (el.HasMarkup && !ValidInlineMarkup(original, el.Text)) { el.HasMarkup = false; el.InlineLinks = null; }
                    RecordTitle(translatedTitles, p, el, original, el.Text);
                    var segment = new Segment(id, p, i, el.Text, original);
                    if (saved == null) repo.AddSegment(segment); else repo.ReplaceSegment(segment); // saved != null: o original nessa posição mudou
                    await repo.SaveAsync(ct);
                }
                t.SetTranslatedPages(p + 1);
                await repo.SaveAsync(ct);
            }

            if (doc.Bookmarks.Count > 0 && !sameLanguage)
            {
                var flat = FlattenBookmarks(doc.Bookmarks);
                for (int idx = 0; idx < flat.Count; idx++)
                {
                    var bm = flat[idx];
                    var original = bm.Title;
                    if (!original.Any(char.IsLetter)) continue;
                    if (translatedTitles.TryGetValue((bm.Page - 1, NormTitle(original)), out var matched))
                    {
                        bm.Title = matched;
                        continue;
                    }
                    if (done.TryGetValue((-1, idx), out var saved) && saved.Matches(original))
                    {
                        bm.Title = saved.Text;
                        continue;
                    }
                    if (!await StillTranslating(t, ct)) return false;
                    bm.Title = await TranslateSegmentAsync(model, original, target, null, ct);
                    var segment = new Segment(id, -1, idx, bm.Title, original);
                    if (saved == null) repo.AddSegment(segment); else repo.ReplaceSegment(segment);
                    await repo.SaveAsync(ct);
                }
            }

            await files.SaveTranslatedAsync(id, writer.Write(doc), ct);
            if (!await StillTranslating(t, ct)) return false;
            t.Complete();
            await repo.SaveAsync(ct);
            return true;
        }
        catch (ConcurrencyConflictException) { return false; } // o usuário pausou enquanto gravávamos progresso
    }

    /// <summary>Grava o erro numa leitura nova (o contexto de quem falhou pode ter ficado inconsistente).</summary>
    public async Task RecordFailureAsync(Guid id, string error, CancellationToken ct)
    {
        var t = await repo.GetAsync(id, ct);
        if (t == null) return;
        t.Fail(error);
        await repo.SaveAsync(ct);
    }

    async Task<bool> StillTranslating(Translation t, CancellationToken ct)
    {
        await repo.ReloadAsync(t, ct);
        return t.Status == TranslationStatus.Translating;
    }

    static async Task<string> DetectLanguageAsync(IAiClient model, List<DocumentPage> pages, CancellationToken ct)
    {
        var sample = string.Join("\n", pages.SelectMany(p => p.Elements).Where(e => e.Type == ElementType.Paragraph).Select(e => e.Text));
        if (sample.Length == 0) throw new InvalidOperationException("Nenhum texto encontrado (PDF escaneado?).");
        var reply = await model.CompleteAsync(
            $"Identify the language of the following text. Reply with only the language name in English, one word.\n\n{sample[..Math.Min(sample.Length, 1500)]}", 10, ct);
        return LanguageName(reply);
    }

    // Modelos pequenos às vezes respondem "The language is English." ou "English (US)": fica a última palavra com maiúscula.
    internal static string LanguageName(string reply)
    {
        var words = Regex.Matches(Regex.Replace(reply, @"\(.*?\)", ""), @"\p{L}+").Select(m => m.Value).ToList();
        return words.LastOrDefault(w => char.IsUpper(w[0])) ?? words.FirstOrDefault() ?? reply.Trim();
    }

    /// <summary>
    /// Traduz um trecho. Só o texto vai no prompt, no formato dos modelos de tradução (hy-mt e afins traduzem tudo o que
    /// recebem, até instruções extras). O contexto vai como conversa: o trecho anterior e a tradução dele, como um turno já
    /// respondido. URLs/e-mails/código vão como marcadores ⟦n⟧. Tentativas: 1) com contexto; 2) sem contexto; 3) sem contexto
    /// nem marcadores, aceita o que vier. Passa para a próxima se um marcador sumir ou a resposta não parecer só a tradução
    /// (tamanho absurdo ou linhas a mais: o modelo repetiu o contexto).
    /// </summary>
    internal static async Task<string> TranslateSegmentAsync(IAiClient model, string text, string target, (string Source, string Translation)? previous, CancellationToken ct, bool hasMarkup = false)
    {
        var (masked, kept) = Protect(text);
        IReadOnlyList<(string, string)>? history = previous is { } prev && prev.Source.Length + prev.Translation.Length <= 1500
            ? [(Prompt(prev.Source, target), prev.Translation)] : null;
        for (int attempt = 1; ; attempt++)
        {
            if (attempt == 3 && hasMarkup)
            {
                // Fallback seguro: modelo quebrou marcação inline (**...**, *...* ou [texto](lnk:N)); traduz sem marcação.
                var plain = StripInlineMarkup(text);
                var (pMasked, pKept) = Protect(plain);
                var pReply = Clean(await model.CompleteAsync(Prompt(pKept.Count > 0 ? pMasked : plain, target), 4096, ct), plain);
                var pResult = pKept.Count > 0 ? Restore(pReply, pKept) : pReply;
                if (pResult != null) return pResult;
                return Clean(await model.CompleteAsync(Prompt(plain, target), 4096, ct), plain);
            }
            bool protect = kept.Count > 0 && attempt <= 2;
            var reply = Clean(await model.CompleteAsync(Prompt(protect ? masked : text, target), 4096, ct, attempt == 1 ? history : null), text);
            var result = protect ? Restore(reply, kept) : reply;
            if (result != null && (attempt == 3 || Plausible(text, result) && (!hasMarkup || ValidInlineMarkup(text, result)))) return result;
        }
    }

    internal static List<DocumentBookmark> FlattenBookmarks(List<DocumentBookmark> roots)
    {
        var list = new List<DocumentBookmark>();
        void Walk(List<DocumentBookmark> nodes) { foreach (var n in nodes) { list.Add(n); Walk(n.Children); } }
        Walk(roots);
        return list;
    }

    internal static string NormTitle(string s) => Regex.Replace(StripInlineMarkup(s), @"\s+", " ").Trim().ToLowerInvariant();

    internal static void RecordTitle(Dictionary<(int Page, string Norm), string> titles, int page, Element el, string original, string translated)
    {
        if (el.Type is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3 || el.Link != null)
            titles.TryAdd((page, NormTitle(original)), StripInlineMarkup(translated));
    }

    // O prompt de tradução recomendado para o Hunyuan-MT; funciona igual nos modelos de uso geral.
    static string Prompt(string text, string target) => $"Translate the following segment into {target}, without additional explanation.\n\n{text}";

    /// <summary>
    /// Tabela (uma célula por linha): as células com letras vão numeradas ("1| ...") em lotes de até ~1500 caracteres, um prompt
    /// por lote. Se a resposta não trouxer todos os números ou perder um marcador, o lote é traduzido célula por célula.
    /// </summary>
    internal static async Task<string> TranslateTableAsync(IAiClient model, string table, string target, CancellationToken ct)
    {
        var cells = table.Split('\n');
        var chunks = new List<List<int>>();
        int size = 0;
        foreach (var k in Enumerable.Range(0, cells.Length).Where(k => cells[k].Any(char.IsLetter)))
        {
            if (chunks.Count == 0 || size + cells[k].Length > 1500) { chunks.Add([]); size = 0; }
            chunks[^1].Add(k);
            size += cells[k].Length;
        }
        foreach (var chunk in chunks)
        {
            var numbered = string.Join("\n", chunk.Select((k, j) => $"{j + 1}| {cells[k]}"));
            var (masked, kept) = Protect(numbered);
            var reply = Restore(await model.CompleteAsync(Prompt(masked, target), 4096, ct), kept);
            var parsed = reply == null ? null : ParseNumbered(reply, chunk.Count);
            for (int j = 0; j < chunk.Count; j++)
                cells[chunk[j]] = parsed?[j] ?? (await TranslateSegmentAsync(model, cells[chunk[j]], target, null, ct)).ReplaceLineEndings(" ");
        }
        return string.Join("\n", cells);
    }

    /// <summary>Linhas "n| texto" → texto de 1 a count, ou null se faltar algum número.</summary>
    internal static string[]? ParseNumbered(string reply, int count)
    {
        var found = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(reply, @"^\s*(\d{1,4})\s*\|\s?(.*?)\s*$", RegexOptions.Multiline))
            found.TryAdd(int.Parse(m.Groups[1].Value), m.Groups[2].Value);
        return Enumerable.Range(1, count).All(found.ContainsKey) ? [.. Enumerable.Range(1, count).Select(n => found[n])] : null;
    }

    // 1) Link cuja âncora já é URL/domínio/e-mail: protege [url](lnk:N) inteiro.
    // 2) Alvo lnk:N de link com texto traduzível: protege só lnk:N para o modelo traduzir a âncora.
    // 3) URL (sem a pontuação final), e-mail e `código inline`: o modelo não deve mexer.
    static readonly Regex Protected = new(
        @"\[(?:(?:https?://|www\.)[^\]]+|[\w.-]+\.(?:com|org|net|io|dev|edu|gov|br|co|ai|app|ly|me)(?:/[^\]]*)?|[\w.+-]+@[\w-]+(?:\.[\w-]+)+)\]\(lnk:\d+\)"
        + @"|(?<=\()lnk:\d+(?=\))"
        + @"|(https?://|www\.)\S+?(?=[.,;:!?)\]]*(\s|$))"
        + @"|[\w.+-]+@[\w-]+(\.[\w-]+)+"
        + @"|`[^`\n]+`",
        RegexOptions.IgnoreCase);

    static readonly Regex InlineLinkPattern = new(@"\[([^\[\]\n]+)\]\((lnk:\d+)\)");
    static readonly Regex RawLinkToken = new(@"lnk:\d+");

    internal static string StripInlineMarkup(string text)
    {
        var s = InlineLinkPattern.Replace(text, "$1");
        s = Regex.Replace(s, @"\*\*\*([^\s*](?:[^*]*[^\s*])?)\*\*\*", "$1");
        s = Regex.Replace(s, @"\*\*([^\s*](?:[^*]*[^\s*])?)\*\*", "$1");
        s = Regex.Replace(s, @"(?<!\*)\*([^\s*](?:[^*]*[^\s*])?)\*(?!\*)", "$1");
        return s;
    }

    /// <summary>Verifica se a tradução preservou os marcadores inline (**negrito**, *itálico* e [texto](lnk:N)) de forma válida.</summary>
    internal static bool ValidInlineMarkup(string source, string translated)
    {
        // Todos os lnk:N do original devem aparecer bem formados como [texto](lnk:N), sem tokens soltos.
        var expectedLinks = RawLinkToken.Matches(source).Select(m => m.Value).Order().ToList();
        var validLinks = InlineLinkPattern.Matches(translated).Select(m => m.Groups[2].Value).Order().ToList();
        var allRawLinks = RawLinkToken.Matches(translated).Select(m => m.Value).Order().ToList();
        if (!expectedLinks.SequenceEqual(validLinks) || !validLinks.SequenceEqual(allRawLinks)) return false;

        // Remove links para validar negrito/itálico balanceados.
        var t = InlineLinkPattern.Replace(translated, "$1");
        var s = InlineLinkPattern.Replace(source, "$1");

        // Contagem de ***, ** e * (ignorando asterisco isolado com espaço dos dois lados, como "2 * 3").
        static (int BoldItalic, int Bold, int Italic) CountMarkers(string x)
        {
            int bi = Regex.Matches(x, @"\*\*\*").Count;
            x = x.Replace("***", "");
            int b = Regex.Matches(x, @"\*\*").Count;
            x = x.Replace("**", "");
            int it = Regex.Matches(x, @"(?<!\s)\*|\*(?!\s)").Count;
            return (bi, b, it);
        }

        var (sBi, sB, sIt) = CountMarkers(s);
        var (tBi, tB, tIt) = CountMarkers(t);
        if (tBi % 2 != 0 || tB % 2 != 0 || tIt % 2 != 0) return false;
        if (sBi > 0 && tBi == 0 && tB == 0) return false;
        if (sB > 0 && tB == 0 && tBi == 0) return false;
        if (sIt > 0 && tIt == 0 && tBi == 0) return false;
        return true;
    }

    internal static (string Masked, List<string> Kept) Protect(string text)
    {
        var kept = new List<string>();
        var masked = Protected.Replace(text, m => { kept.Add(m.Value); return $"⟦{kept.Count}⟧"; });
        return (masked, kept);
    }

    /// <summary>Null se algum marcador sumiu na resposta.</summary>
    internal static string? Restore(string reply, List<string> kept)
    {
        for (int i = 1; i <= kept.Count; i++)
        {
            var marker = $"⟦{i}⟧";
            if (!reply.Contains(marker)) return null;
            reply = reply.Replace(marker, kept[i - 1]);
        }
        return reply;
    }

    // Tira o que modelos costumam acrescentar: "Here is the translation:" na primeira linha e aspas em volta de tudo.
    internal static string Clean(string reply, string source)
    {
        var s = reply.Trim();
        var nl = s.IndexOf('\n');
        if (nl > 0 && nl < 60 && s[..nl].TrimEnd().EndsWith(':') && !source.Split('\n')[0].TrimEnd().EndsWith(':')) s = s[(nl + 1)..].Trim();
        if (s.Length > 1 && s[0] is '"' or '“' && s[^1] is '"' or '”' && !source.TrimStart().StartsWith('"') && !source.TrimStart().StartsWith('“')) s = s[1..^1].Trim();
        return s;
    }

    // Parece só a tradução? Tamanho razoável (texto de 40+ caracteres) e no máximo uma linha a mais que o original
    // (linhas a mais = o modelo repetiu o contexto ou acrescentou comentário).
    static bool Plausible(string source, string translated)
    {
        static int Lines(string s) => s.Split('\n').Count(l => l.Trim().Length > 0);
        return Lines(translated) <= Lines(source) + 1
            && (source.Length < 40 || translated.Length >= source.Length * .3 && translated.Length <= source.Length * 3);
    }
}
