using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace PdfTranslator.Infrastructure.Pdf;

/// <summary>
/// Lê um PDF de livro (PdfPig) e devolve elementos (títulos, parágrafos, listas, imagens...) em ordem de leitura.
/// Etapas: linhas → blocos (Docstrum) → <see cref="SplitBlock"/> → <see cref="Classify"/> (PdfReader.Classification.cs)
/// → <see cref="ReadingOrder"/> → <see cref="Batch"/> em lotes para o tradutor.
/// </summary>
public partial class PdfReader : IPdfReader
{
    const int MaxBatchChars = 1500;
    // Travessão (—/–) fica de fora: em pt/es ele abre diálogo, não item de lista.
    internal static readonly Regex Bullet = new(@"^([•▪◦●■*]|\d{1,3}[.)]|\[\d{1,3}\]|[a-z]\))\s+"); // [n]: lista de referências
    static readonly Regex BoldFont = new("Bold|Black|Heavy|Semibold|Demi", RegexOptions.IgnoreCase);
    static readonly Regex ItalicFont = new("Italic|Oblique|Slant|Cursive", RegexOptions.IgnoreCase);
    static readonly Regex MonoFont = new("Mono|Consol|Courier|Menlo|Code|Inconsolata", RegexOptions.IgnoreCase);
    static readonly Regex SerifFont = new("Times|Garamond|Minion|Georgia|Serif|Palatino|Book|Cambria|Baskerville|Caslon|Century|Charter|Utopia|Bodoni|Didot|Sabon|Janson|Bembo|Constantia|CMR|LMRoman|Merriweather", RegexOptions.IgnoreCase);
    static readonly Regex PurePageNum = new(@"^[-–—\s]*(\d{1,4}|[ivxlcdm]{1,6})[-–—\s]*$", RegexOptions.IgnoreCase);
    static readonly Regex RunningPageNum = new(@"^\d{1,4}\s+\S|\S\s+\d{1,4}(\s*/\s*\d{1,4})?$|\b(page|página|pág\.?|p\.)\s*\d{1,4}\b", RegexOptions.IgnoreCase);
    static bool IsSerif(string? font) => font != null && SerifFont.IsMatch(font) && !font.Contains("Sans", StringComparison.OrdinalIgnoreCase);
    static bool IsBoldLetter(Letter l) => BoldFont.IsMatch(l.FontName ?? "") || l.FontDetails?.IsBold == true;
    static bool IsItalicLetter(Letter l) => ItalicFont.IsMatch(l.FontName ?? "") || l.FontDetails?.IsItalic == true;

    internal static Ln ToLn(TextLine tl, List<PageLink>? links = null, List<Box>? vectorBullets = null)
    {
        var words = tl.Words.OrderBy(w => w.BoundingBox.Left).ToList(); // em fonte grande o Docstrum às vezes embaralha a ordem das palavras
        var styled = words.Select(w =>
        {
            bool bld = w.Letters.Count(IsBoldLetter) * 2 > w.Letters.Count;
            bool itl = w.Letters.Count(IsItalicLetter) * 2 > w.Letters.Count;
            var lnk = links?.FirstOrDefault(pl => InsideBox(pl.Box, w.BoundingBox))?.Link;
            return new StyledWord(w.Text, bld, itl, lnk);
        }).ToList();
        var bold = styled.Select(w => w.Bold).ToList();
        var term = string.Join(" ", words.Where((_, i) => bold.Take(i + 1).All(b => b)).Select(w => w.Text));
        var b = tl.BoundingBox;
        var letters = words.SelectMany(w => w.Letters).ToList();
        var lineLink = styled.Count > 0 && styled[0].Link != null && styled.All(w => w.Link == styled[0].Link) ? styled[0].Link : null;
        var ln = new Ln(b.Top, b.Bottom, b.Left, b.Right, letters.Average(l => l.PointSize), string.Join(" ", words.Select(w => w.Text)).Trim(), term,
            bold.All(x => x),
            letters.Count(l => MonoFont.IsMatch(l.FontName ?? "")) * 2 > letters.Count,
            letters.Count(l => MathFont.IsMatch(l.FontName ?? "")) * 10 >= letters.Count * 3, // fórmula: 30%+ (dígitos e "=" costumam vir na fonte do texto)
            letters.Count(l => IsSerif(l.FontName)) * 2 > letters.Count,
            Mode(letters.Select(l => Math.Round(l.StartBaseLine.Y, 1)), b.Bottom),
            styled.All(w => w.Italic),
            false,
            lineLink,
            styled);
        return vectorBullets != null && HasVectorBulletLeft(ln, vectorBullets) ? ln with { HasBullet = true } : ln;
    }

    public DocumentContent Read(string path)
    {
        using var pdf = PdfDocument.Open(path);
        byte[]? raw = null;
        byte[] Raw() => raw ??= File.ReadAllBytes(path); // só lê o arquivo de novo se precisar recortar algo
        var pages = new List<(List<List<Ln>> Blocks, List<(double Top, double Bottom, double Left, double W, byte[] Png)> Imgs, List<Element> Fixed, double W, double H, bool ImageOnly)>();
        var sizeCount = new Dictionary<double, int>();
        var all = pdf.GetPages().ToList();
        bool scannedDoc = all.Count(IsImageOnly) * 2 > all.Count; // capa só de imagem num livro com texto não vai para o OCR
        foreach (var page in all)
        {
            var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters).ToList();
            var rules = Rules(page);
            var hRules = rules.Where(IsH).ToList();
            // Tabelas e diagramas primeiro: suas palavras saem do texto corrido (senão o XY-cut lê a tabela coluna por coluna
            // e os rótulos do diagrama viram parágrafos soltos).
            var fixedItems = new List<Element>();
            var tableBoxes = new List<Box>();
            foreach (var g in FindGrids(rules))
            {
                var inside = words.Where(w => Inside(g.Box, w)).ToList();
                if (!inside.Any(w => w.Text.Any(char.IsLetter))) continue; // grade decorativa
                fixedItems.Add(TableElement(g, inside));
                tableBoxes.Add(g.Box);
                words = [.. words.Except(inside)];
            }
            var figureBoxes = FindFigures(page, tableBoxes, words);
            foreach (var box in figureBoxes)
            {
                fixedItems.Add(Picture(Snapshot(Raw(), page.Number - 1, page.Height, box), box));
                words = [.. words.Where(w => !Inside(box, w))];
            }
            bool imgOnly = IsImageOnly(page);
            bool scanned = scannedDoc && imgOnly;
            var pageLinks = scanned ? [] : ExtractLinks(pdf, page, hRules);
            var vectorBullets = scanned ? [] : FindVectorBullets(page, tableBoxes, figureBoxes);
            var blocks = scanned ? ParseTsv(OcrTsv(path, Raw(), page), page.Height, OcrDpi)
                : (words.Count > 0 ? DocstrumBoundingBoxes.Instance.GetBlocks(words) : [])
                .Select(b => RowOrder(b.TextLines.Where(l => l.Words.Any(w => w.Letters.Count > 0))
                    .Select(tl => ToLn(tl, pageLinks, vectorBullets)).Where(l => l.Text.Length > 0)
                    .Select(l => (new Box(l.Top, l.Bottom, l.Left, l.Right), l)).ToList()).Select(x => x.Item).ToList())
                .Where(b => b.Count > 0).ToList();
            foreach (var l in blocks.SelectMany(b => b))
                sizeCount[R(l.Size)] = sizeCount.GetValueOrDefault(R(l.Size)) + l.Text.Length;

            var imgs = new List<(double, double, double, double, byte[])>();
            foreach (var img in scanned ? [] : page.GetImages()) // página escaneada: a imagem é a própria página, já virou texto
            {
                double top = Math.Clamp(img.BoundingBox.Top, 0, page.Height);
                double bottom = Math.Clamp(img.BoundingBox.Bottom, 0, page.Height);
                double left = Math.Clamp(img.BoundingBox.Left, 0, page.Width);
                double right = Math.Clamp(img.BoundingBox.Right, 0, page.Width);
                if (right - left < 16 || top - bottom < 16) continue; // ícones/decoração
                byte[] bytes = img.TryGetPng(out var png) ? png : img.RawBytes.ToArray();
                try { QuestPDF.Infrastructure.Image.FromBinaryData(bytes); } // descarta formatos que não decodificam
                catch { continue; }
                imgs.Add((top, bottom, left, right - left, bytes));
            }
            pages.Add((blocks, imgs, fixedItems, page.Width, page.Height, imgOnly));
        }

        var body = sizeCount.Count > 0 ? sizeCount.MaxBy(kv => kv.Value).Key : 10;
        var bodyLines = pages.SelectMany((p, i) => p.Blocks.SelectMany(b => b).Where(l => Math.Abs(l.Size - body) < .6).Select(l => (Par: i % 2, l))).ToList();
        double[] Margin(Func<Ln, double> side, double fallback)
        {
            var all = Mode(bodyLines.Select(x => Math.Round(side(x.l) / 2) * 2), fallback);
            return [.. new[] { 0, 1 }.Select(par => Mode(bodyLines.Where(x => x.Par == par).Select(x => Math.Round(side(x.l) / 2) * 2), all))];
        }

        var rawFeats = pages.Select((p, i) => p.Blocks.SelectMany(b => SplitBlock(b, body)).Select(ls => new Feat(i, p.H, ls)).ToList()).ToList();
        var feats = rawFeats.Select(p => p.Where(f => f.Text.Any(char.IsLetter)).ToList()).ToList(); // descarta números de página, marcadores soltos

        // Cabeçalho/rodapé corrido: mesmo texto (ignorando números) em 3+ páginas, no topo ou na base. A posição protege "Capítulo N".
        static string Norm(string s) => new(s.Where(c => !char.IsDigit(c)).ToArray());
        // Título maior que o corpo não é cabeçalho corrido, mesmo repetido no topo (ex.: "Referências" em todo fim de capítulo).
        bool Edge(Feat f) => (f.Top > f.PageH * .88 || f.Bottom < f.PageH * .12) && f.Size <= body * 1.15;
        var runningGroups = feats.SelectMany(p => p.Where(Edge).GroupBy(f => Norm(f.Text)).Select(g => g.First()))
            .GroupBy(f => Norm(f.Text)).Where(g => g.Count() >= 3).ToList();
        var running = runningGroups.Select(g => g.Key).ToHashSet();
        // Cabeçalho/rodapé corrido que realmente contém número de página (na ponta ou com "Page/Página", variando entre páginas).
        var runningNumbered = runningGroups
            .Where(g => g.All(f => RunningPageNum.IsMatch(f.Text.Trim())) && g.Select(f => f.Text.Trim()).Distinct().Count() >= 2)
            .Select(g => g.Key).ToHashSet();
        bool IsRunning(Feat f) => Edge(f) && running.Contains(Norm(f.Text));

        // Numeração de página: detectada se 3+ páginas têm número isolado (arábico/romano) ou cabeçalho/rodapé numerado nas bordas.
        bool IsPageNumberCandidate(Feat f, int blocksOnPage) => Edge(f) && f.Lines.Count == 1
            && (PurePageNum.IsMatch(f.Text.Trim()) || blocksOnPage >= 2 && runningNumbered.Contains(Norm(f.Text)));
        var pageHasNum = rawFeats.Select((p, i) => !pages[i].ImageOnly && p.Any(f => IsPageNumberCandidate(f, p.Count))).ToList();
        bool hasPagination = pageHasNum.Count(x => x) >= 3;

        var heads = feats.SelectMany(p => p).Where(f => f.Lines.Count <= 3 && f.Size > body * 1.15 && !IsRunning(f))
            .Select(f => f.Size).Distinct().OrderDescending().ToList();
        // Parágrafos do corpo com 3+ linhas dizem como o livro alinha (justificado ou à esquerda) e qual a entrelinha típica,
        // usada nos blocos de uma linha só.
        var paras = feats.SelectMany(p => p).Where(f => f.Lines.Count >= 3 && Math.Abs(f.Size - body) < .6 && !f.Lines.Any(l => l.Mono)).ToList();
        bool justified = paras.Count == 0 || paras.Count(f => f.FlushRight) * 2 >= paras.Count;
        double lineFactor = paras.Count == 0 ? 1.2 : Math.Clamp(paras.Select(f => f.LineFactor).Order().ElementAt(paras.Count / 2), 1, 2);
        double LineHeight(Feat f) => f.LineFactor > 0 ? Math.Clamp(f.LineFactor, 1, 2) : lineFactor;
        var stats = new Stats(body, Margin(l => l.Left, 0), Margin(l => l.Right, 1000), heads, justified);

        var docPages = feats.Select((page, i) =>
        {
            var imgs = pages[i].Imgs;
            var near = imgs.Select(m => (m.Top, m.Bottom))
                .Concat(pages[i].Fixed.Where(e => e.Type == ElementType.Image).Select(e => (e.Box!.Top, e.Box.Bottom))).ToList();
            Box Pad(Feat f) => new(f.Top + 2, f.Bottom - 2, f.Left - 2, f.Right + 2);
            var items = ReadingOrder(page.Where(f => !IsRunning(f))
                    .Select(f => f.Lines.All(l => l.Math)
                        ? Picture(Snapshot(Raw(), i, pages[i].H, Pad(f)), Pad(f)) // fórmula: recorte do original, não traduz
                        : Classify(f, stats, near) with
                        {
                            Box = new(f.Top, f.Bottom, f.Left, f.Right), FontSize = f.Size, LineHeight = LineHeight(f),
                            Serif = f.Lines.Count(l => l.Serif) * 2 > f.Lines.Count,
                        })
                .Concat(imgs.Select(m => new Element(ElementType.Image, "", m.Png, m.W, Box: new(m.Top, m.Bottom, m.Left, m.Left + m.W))))
                .Concat(pages[i].Fixed)
                .Select(e => (e.Box!, e))).ToList();
            // Notas de rodapé vão para o fim da página de origem.
            var elements = Batch([.. items.Where(x => x.Type != ElementType.Footnote), .. items.Where(x => x.Type == ElementType.Footnote)], MaxBatchChars);
            return new DocumentPage(pages[i].W, pages[i].H, stats.ML[i % 2], stats.MR[i % 2], elements, hasPagination && pageHasNum[i]);
        }).ToList();

        return new DocumentContent(docPages, ExtractBookmarks(pdf));
    }

    // Docstrum às vezes junta parágrafos, subtítulos, entradas de sumário, itens de lista ou glossário num bloco só.
    internal static IEnumerable<List<Ln>> SplitBlock(List<Ln> lines, double body)
    {
        var minL = lines.Min(l => l.Left);
        var cur = new List<Ln>();
        foreach (var l in lines)
        {
            if (cur.Count > 0 && (l.Mono != cur[^1].Mono || l.Math != cur[^1].Math)) { yield return cur; cur = []; } // código e fórmula nunca se misturam com texto
            else if (cur.Count > 0 && Math.Abs(l.Size - cur[^1].Size) > cur[^1].Size * .15) { yield return cur; cur = []; } // título colado no texto
            else if (cur.Count > 0 && l.LineLink != cur[^1].LineLink) { yield return cur; cur = []; } // linhas de sumário/links com destinos distintos
            if (cur.Count > 0 && !l.Mono) // em código, recuo é indentação e "*" não é marcador
            {
                bool indent = !Bullet.IsMatch(cur[0].Text) && !cur[0].HasBullet && l.Left - minL > body * .8 && l.Left - minL < body * 4 && cur[^1].Left - minL < body * .5;
                bool term = l.BoldTerm.Length > 0 && !l.AllBold && cur[0].BoldTerm.Length > 0 && !cur[0].AllBold;
                bool curEndsBold = cur[^1].Words is { Count: > 0 } cw && cw[^1].Bold;
                bool nextStartsBold = l.Words is { Count: > 0 } nw && nw[0].Bold;
                bool afterBoldHeading = cur.Count <= 3 && cur.All(x => x.AllBold) && !cur[^1].Text.EndsWith('.') && !l.AllBold && !nextStartsBold;
                bool beforeBoldHeading = !cur[^1].AllBold && !curEndsBold && l.AllBold && l.Text.Length < 120 && !l.Text.EndsWith('.');
                if (Bullet.IsMatch(l.Text) || l.HasBullet || indent || term || afterBoldHeading || beforeBoldHeading) { yield return cur; cur = []; }
            }
            cur.Add(l);
        }
        if (cur.Count > 0) yield return cur;
    }


    internal static string JoinLines(IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines.Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (sb.Length > 0 && sb[^1] == '-') sb.Length--; // junta palavra hifenizada
            else if (sb.Length > 0) sb.Append(' ');
            sb.Append(l);
        }
        return sb.ToString();
    }

    // Junta elementos consecutivos do mesmo tipo e alinhamento em lotes ≤ max (menos chamadas ao modelo) e títulos quebrados em vários blocos.
    // Imagens e legendas ficam sozinhas. Texto só junta se as caixas se sobrepõem na horizontal (não junta colunas lado a lado);
    // o lote fica com a união das caixas.
    internal static List<Element> Batch(List<Element> items, int max)
    {
        var result = new List<Element>();
        foreach (var it in items)
        {
            var last = result.Count > 0 ? result[^1] : null;
            var sep = it.Type is ElementType.ListItem or ElementType.GlossaryEntry or ElementType.Code ? "\n" : "\n\n";
            bool same = last?.Type == it.Type && last.Alignment == it.Alignment
                && last.Bold == it.Bold && last.Italic == it.Italic
                && last.Link == null && it.Link == null
                && last.InlineLinks == null && it.InlineLinks == null
                && (last.Box == null || it.Box == null || last.Box.OverlapsHorizontally(it.Box));
            if (same && it.Type is ElementType.Paragraph or ElementType.Quote or ElementType.Footnote or ElementType.ListItem or ElementType.GlossaryEntry or ElementType.Code && last!.Text.Length + it.Text.Length + sep.Length <= max)
                result[^1] = Merge(last!, it, sep);
            else if (last?.Type == it.Type && last.Link == null && it.Link == null && last.InlineLinks == null && it.InlineLinks == null && it.Type is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3) // título quebrado em blocos, mesmo com alinhamentos diferentes
                result[^1] = Merge(last!, it, " ");
            else
                result.Add(it with { });
        }
        return result;
    }

    // ParagraphGap: média dos vãos entre as partes juntadas (o PdfWriter reproduz esse espaço entre parágrafos/itens).
    static Element Merge(Element a, Element b, string sep) => a with
    {
        Text = a.Text + sep + b.Text,
        Box = a.Box == null || b.Box == null ? a.Box ?? b.Box : a.Box.Union(b.Box),
        FontSize = Math.Max(a.FontSize, b.FontSize),
        HasMarkup = a.HasMarkup || b.HasMarkup,
        ParagraphGap = sep == " " || a.Box == null || b.Box == null ? a.ParagraphGap : AverageGap(a.ParagraphGap, Math.Max(0, a.Box.Bottom - b.Box.Top)),
    };

    static double AverageGap(double current, double gap) => current > 0 ? (current + gap) / 2 : gap;

}
