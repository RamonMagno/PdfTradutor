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
            var pages = reader.Read(files.OriginalPath(id));
            var target = Languages.EnglishName(t.TargetLanguage);
            var source = t.SourceLanguage ?? await DetectLanguageAsync(model, pages, ct);
            t.PrepareProcessing(source, pages.Count);
            await repo.SaveAsync(ct);
            bool sameLanguage = source.Contains(target, StringComparison.OrdinalIgnoreCase);

            var done = await repo.GetSegmentsAsync(id, ct);
            (string Source, string Translation)? previous = null; // último trecho: contexto para o próximo
            for (int p = 0; p < pages.Count; p++)
            {
                var texts = pages[p].Elements.Where(e => e.IsTranslatable).ToList();
                for (int i = 0; i < texts.Count && !sameLanguage; i++)
                {
                    var original = texts[i].Text;
                    if (done.TryGetValue((p, i), out var saved) && saved.Matches(original))
                    {
                        texts[i].Text = saved.Text;
                        if (texts[i].Type != ElementType.Table) previous = (original, saved.Text);
                        continue;
                    }
                    if (!await StillTranslating(t, ct)) return false;
                    if (texts[i].Type == ElementType.Table) texts[i].Text = await TranslateTableAsync(model, original, target, ct);
                    else previous = (original, texts[i].Text = await TranslateSegmentAsync(model, original, target, previous, ct));
                    var segment = new Segment(id, p, i, texts[i].Text, original);
                    if (saved == null) repo.AddSegment(segment); else repo.ReplaceSegment(segment); // saved != null: o original nessa posição mudou
                    await repo.SaveAsync(ct);
                }
                t.SetTranslatedPages(p + 1);
                await repo.SaveAsync(ct);
            }

            await files.SaveTranslatedAsync(id, writer.Write(pages), ct);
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
    internal static async Task<string> TranslateSegmentAsync(IAiClient model, string text, string target, (string Source, string Translation)? previous, CancellationToken ct)
    {
        var (masked, kept) = Protect(text);
        IReadOnlyList<(string, string)>? history = previous is { } prev && prev.Source.Length + prev.Translation.Length <= 1500
            ? [(Prompt(prev.Source, target), prev.Translation)] : null;
        for (int attempt = 1; ; attempt++)
        {
            bool protect = kept.Count > 0 && attempt <= 2;
            var reply = Clean(await model.CompleteAsync(Prompt(protect ? masked : text, target), 4096, ct, attempt == 1 ? history : null), text);
            var result = protect ? Restore(reply, kept) : reply;
            if (result != null && (attempt == 3 || Plausible(text, result))) return result;
        }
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

    // URL (sem a pontuação final), e-mail e `código inline`: o modelo não deve mexer.
    static readonly Regex Protected = new(@"(https?://|www\.)\S+?(?=[.,;:!?)\]]*(\s|$))|[\w.+-]+@[\w-]+(\.[\w-]+)+|`[^`\n]+`");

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
