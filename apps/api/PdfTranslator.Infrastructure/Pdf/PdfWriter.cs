using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Documents;
using QuestPDF.Drawing;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokens;

namespace PdfTranslator.Infrastructure.Pdf;

/// <summary>
/// Gera o PDF traduzido (QuestPDF): uma página por página do original, do mesmo tamanho, com cada bloco na posição original
/// (<see cref="Element.Box"/>). O texto traduzido costuma ser maior, então a página tem folga: o conteúdo desce e pode ocupar
/// metade da margem de baixo; se ainda não couber, a página toda é reduzida em passos até 80% (<see cref="Scales"/>); o que
/// ainda sobrar continua numa página extra do mesmo tamanho. Notas de rodapé ficam presas embaixo (Footer), e numeração de
/// página só entra quando o original tinha numeração. Links internos (SectionLink), externos (Hyperlink), formatação inline
/// (**negrito** / *itálico*) e bookmarks laterais (Outlines) são preservados.
/// </summary>
public class PdfWriter : IPdfWriter
{
    internal static readonly float[] Scales = [1f, .95f, .9f, .85f, .8f];

    /// <summary>Positioned: cada bloco no lugar e notas no Footer. NotesInBody: notas no fim do texto (o Footer não continua
    /// na página seguinte, então notas altas demais não cabem nele). Simple: blocos empilhados na largura toda, sem os vãos
    /// do original, notas no fim; tudo pode continuar na página seguinte.</summary>
    internal enum Layout { Positioned, NotesInBody, Simple }

    internal record TextRun(string Text, bool Bold = false, bool Italic = false, ElementLink? Link = null);

    public byte[] Write(DocumentContent document)
    {
        var pages = document.Pages;
        var fits = pages.Select((p, i) => FitPage(p, i + 1)).ToList();
        var pageStarts = new int[pages.Count];
        int curPage = 1;
        for (int i = 0; i < pages.Count; i++) { pageStarts[i] = curPage; curPage += fits[i].PageCount; }

        byte[] bytes;
        try
        {
            bytes = Document.Create(doc =>
            {
                for (int i = 0; i < pages.Count; i++)
                {
                    var k = i;
                    doc.Page(pg => Page(pg, pages[k], (fits[k].Scale, fits[k].Layout), k + 1, pages.Count, emitLinks: true));
                }
            }).GeneratePdf();
        }
        catch (DocumentLayoutException e) { throw Unbuildable("o PDF traduzido", e); }

        return document.Bookmarks.Count > 0 ? AttachBookmarks(bytes, document.Bookmarks, pageStarts) : bytes;
    }

    internal byte[] Write(List<DocumentPage> pages) => Write(new DocumentContent(pages, []));

    static (float Scale, Layout Layout, int PageCount) FitPage(DocumentPage p, int number)
    {
        try { return FitWithCount(p); }
        catch (DocumentLayoutException e) { throw Unbuildable($"a página {number} do PDF traduzido", e); }
    }

    // Os trechos já estão salvos: "Retomar" só remonta o PDF, não traduz de novo.
    static DomainException Unbuildable(string what, Exception e) =>
        new($"Não foi possível montar {what}: há um bloco que não cabe na página. A tradução está salva; use \"Retomar\" depois de atualizar o app.", e);

    // Mede de verdade: gera a página sozinha em cada escala e fica com a primeira que cabe em 1 página.
    // A fonte e a entrelinha do QuestPDF não são as do original, então contar caracteres não basta.
    // Layout que não monta (DocumentLayoutException) passa para o seguinte; o Simple só falha se um bloco sozinho não cabe.
    internal static (float Scale, Layout Layout) Fit(DocumentPage p)
    {
        var (s, l, _) = FitWithCount(p);
        return (s, l);
    }

    static (float Scale, Layout Layout, int PageCount) FitWithCount(DocumentPage p)
    {
        foreach (var layout in new[] { Layout.Positioned, Layout.NotesInBody })
        {
            if (layout == Layout.NotesInBody && !p.Elements.Any(e => e.Type == ElementType.Footnote)) continue;
            try
            {
                int lastCount = 1;
                foreach (var s in Scales)
                {
                    lastCount = PageCount(p, (s, layout));
                    if (lastCount == 1) return (s, layout, 1);
                }
                return (Scales[^1], layout, lastCount);
            }
            catch (DocumentLayoutException) { }
        }
        int simpleCount = PageCount(p, (1f, Layout.Simple));
        return (1f, Layout.Simple, simpleCount);
    }

    static int PageCount(DocumentPage p, (float, Layout) fit)
    {
        using var pdf = PdfDocument.Open(Document.Create(doc => doc.Page(pg => Page(pg, p, fit, 1, 0, emitLinks: false))).GeneratePdf());
        return pdf.NumberOfPages;
    }

    static void Page(PageDescriptor pg, DocumentPage p, (float Scale, Layout Layout) fit, int origPage, int validPages, bool emitLinks)
    {
        var body = p.Elements.Where(e => e.Type != ElementType.Footnote).ToList();
        var notes = p.Elements.Where(e => e.Type == ElementType.Footnote).ToList();
        var boxes = p.Elements.Select(e => e.Box!).ToList();
        bool notesInFooter = fit.Layout == Layout.Positioned;
        bool hasFooter = (notesInFooter && notes.Count > 0) || p.HasPageNumber;

        // Área do texto: margens do corpo do livro, alargadas se algum bloco (imagem, título) passa delas.
        double left = Math.Clamp(boxes.Select(b => b.Left).Append(p.MarginLeft).Min(), 0, p.Width / 2);
        double right = Math.Clamp(boxes.Select(b => b.Right).Append(p.MarginRight).Max(), p.Width / 2, p.Width);
        double minBottom = boxes.Count > 0 ? boxes.Min(b => b.Bottom) : 36;
        // Sem rodapé (nem notas nem numeração): permite capa full-bleed até a borda inferior (bottom = 0).
        double bottom = !hasFooter && minBottom < 18 ? Math.Max(0, minBottom) : Math.Clamp(minBottom / 2, 18, 72);
        double maxH = Math.Max(1, p.Height - bottom);
        double contentW = Math.Max(1, right - left);

        pg.Size((float)p.Width, (float)p.Height, Unit.Point);
        pg.MarginTop(0);
        pg.MarginBottom((float)bottom);
        pg.MarginLeft((float)left);
        pg.MarginRight((float)(p.Width - right));
        pg.DefaultTextStyle(s => s.FontSize(11));

        IContainer content = emitLinks ? pg.Content().Section($"page-{origPage}") : pg.Content();
        content.Scale(fit.Scale).Column(col =>
        {
            if (fit.Layout == Layout.Simple) foreach (var e in body) Simple(col.Item().PaddingTop(4), e, contentW, maxH, validPages, emitLinks);
            else Place(col, body, left, contentW, p.Height, maxH, validPages, emitLinks);
            if (!notesInFooter) Notes(col.Item().PaddingTop(8), notes, validPages, emitLinks);
        });

        if (hasFooter)
        {
            pg.Footer().Column(col =>
            {
                if (notesInFooter) Notes(col.Item(), notes, validPages, emitLinks);
                if (p.HasPageNumber) col.Item().AlignCenter().Text(t => t.CurrentPageNumber().FontSize(8));
            });
        }
    }

    static void Notes(IContainer c, List<Element> notes, int validPages, bool emitLinks) => c.Column(col =>
    {
        if (notes.Count > 0) col.Item().PaddingTop(4).Width(120).LineHorizontal(0.5f);
        foreach (var n in notes) RenderTextBlock(Style(col.Item(), n), n, 8.5, false, false, validPages, emitLinks);
    });

    // Layout de emergência: o bloco na largura toda, sem posição nem vão do original.
    static void Simple(IContainer c, Element e, double contentW, double maxH, int validPages, bool emitLinks)
    {
        if (e.Type == ElementType.Image)
        {
            var (w, h) = ImageSize(e.Box!, contentW, maxH);
            c.Width(w).Height(h).Image(e.Image!).FitUnproportionally();
        }
        else Render(Style(c, e), e, validPages, emitLinks);
    }

    // Empilha os elementos mantendo o espaço vertical original entre eles, seguindo o mesmo XY-cut do PdfReader: colunas viram
    // uma Row (cada coluna na sua posição X, empilhada do mesmo jeito); faixas horizontais se empilham. O que não dá para cortar
    // vai por linhas: elementos na mesma altura (imagem ao lado do texto, sumário) ficam lado a lado.
    static void Place(ColumnDescriptor col, List<Element> items, double x0, double width, double prevBottom, double maxH, int validPages, bool emitLinks)
    {
        var parts = PdfReader.Cut(items, e => e.Box!, out var vertical);
        if (parts.Count > 1)
        {
            if (vertical) Columns(col, parts, x0, width, prevBottom, maxH, validPages, emitLinks);
            else foreach (var part in parts) { Place(col, part, x0, width, prevBottom, maxH, validPages, emitLinks); prevBottom = part.Min(e => e.Box!.Bottom); }
            return;
        }
        foreach (var row in Rows(items))
        {
            var groups = Groups(row);
            if (groups.Count > 1) Columns(col, groups, x0, width, prevBottom, maxH, validPages, emitLinks);
            else
            {
                var gap = (float)Math.Max(0, prevBottom - row.Max(e => e.Box!.Top) - Slack(row));
                for (int k = 0; k < row.Count; k++) Block(col.Item().PaddingTop(k == 0 ? gap : 0), row[k], x0, width, maxH, validPages, emitLinks);
            }
            prevBottom = row.Min(e => e.Box!.Bottom);
        }
    }

    // O PdfReader mede a caixa das letras (da linha de base ao topo das maiúsculas, ~0,7 do tamanho); o QuestPDF desenha a
    // linha inteira (entrelinha × tamanho). Descontar a diferença do vão original põe as linhas de base no lugar; sem isso
    // cada bloco desce um pouco e o espaço entre blocos fica maior que no original. Imagem e tabela não têm folga.
    static double Slack(Element e) =>
        e.Type is ElementType.Image or ElementType.Table ? 0 : Math.Max(0, ((e.LineHeight > 0 ? e.LineHeight : 1.2) - .7) * Size(e, 11));

    static double Slack(IEnumerable<Element> next) => next.Max(Slack);

    // Grupos lado a lado numa Row. Cada grupo conta o espaço a partir do topo do conjunto: coluna que começa mais abaixo fica mais abaixo.
    // A folga já descontada na Row volta para dentro dos grupos (top + slack), senão a coluna de baixo seria descontada duas vezes.
    static void Columns(ColumnDescriptor col, List<List<Element>> groups, double x0, double width, double prevBottom, double maxH, int validPages, bool emitLinks)
    {
        // Coluna estreita demais para o que tem dentro (rótulo de diagrama, marcador de lista) não monta: empilha os grupos.
        if (groups.Any(g => Math.Min(g.Max(e => e.Box!.Right), x0 + width) - Math.Max(g.Min(e => e.Box!.Left), x0) < g.Max(MinWidth)))
        {
            foreach (var g in groups) { Place(col, g, x0, width, prevBottom, maxH, validPages, emitLinks); prevBottom = g.Min(e => e.Box!.Bottom); }
            return;
        }
        var top = groups.Max(g => g.Max(e => e.Box!.Top));
        var slack = Slack(groups.SelectMany(g => g));
        col.Item().PaddingTop((float)Math.Max(0, prevBottom - top - slack)).Row(r =>
        {
            double x = x0;
            foreach (var g in groups)
            {
                double gl = Math.Max(g.Min(e => e.Box!.Left), x), gr = Math.Min(g.Max(e => e.Box!.Right), x0 + width);
                if (gr - gl < 1) continue;
                if (gl > x) r.ConstantItem((float)(gl - x));
                r.ConstantItem((float)(gr - gl)).Column(c => Place(c, g, gl, gr - gl, top + slack, maxH, validPages, emitLinks));
                x = gr;
            }
        });
    }

    // Largura mínima para o bloco montar: uma letra; lista (marcador de 2em), código e tabela (padding das células) pedem mais.
    static double MinWidth(Element e) => Size(e, 11) * (e.Type is ElementType.ListItem or ElementType.Code or ElementType.Table ? 3 : 1);

    // Mesma regra do PdfReader.RowOrder: blocos que se sobrepõem em mais de metade da altura menor estão na mesma linha.
    internal static List<List<Element>> Rows(List<Element> items)
    {
        var rows = new List<List<Element>>();
        foreach (var e in items)
        {
            if (rows.Count > 0 && PdfReader.SameRow(rows[^1][0].Box!, e.Box!)) rows[^1].Add(e);
            else rows.Add([e]);
        }
        return rows;
    }

    // Separa uma linha em grupos que se sobrepõem na horizontal (cada coluna vira um grupo), da esquerda para a direita.
    internal static List<List<Element>> Groups(List<Element> row)
    {
        var groups = new List<List<Element>>();
        foreach (var e in row.OrderBy(e => e.Box!.Left))
        {
            if (groups.Count > 0 && e.Box!.Left < groups[^1].Max(x => x.Box!.Right)) groups[^1].Add(e);
            else groups.Add([e]);
        }
        // Volta para a ordem de leitura dentro de cada grupo.
        return [.. groups.Select(g => row.Where(g.Contains).ToList())];
    }

    // Dimensões finais da imagem mantendo a proporção exata desenhada na caixa do PDF original (b.Width × b.Height).
    static (float W, float H) ImageSize(Box b, double availW, double availH)
    {
        double w = Math.Min(b.Width, Math.Max(1, availW));
        double h = b.Width > 0 ? b.Height * (w / b.Width) : b.Height;
        if (h > availH && h > 0)
        {
            double s = availH / h;
            w *= s;
            h = availH;
        }
        return ((float)Math.Max(1, w), (float)Math.Max(1, h));
    }

    // Um elemento dentro da faixa [x0, x0+width], na sua posição X. O texto vai até a borda direita (traduzido cresce),
    // exceto citação, que mantém o recuo da direita. Centralizado/à direita usa a faixa toda para alinhar como no original.
    static void Block(IContainer c, Element e, double x0, double width, double maxH, int validPages, bool emitLinks)
    {
        var b = e.Box!;
        double offset = Math.Clamp(b.Left - x0, 0, width - 1);
        if (e.Type == ElementType.Image)
        {
            var (imgW, imgH) = ImageSize(b, width - offset, maxH);
            c.PaddingLeft((float)offset).Width(imgW).Height(imgH).Image(e.Image!).FitUnproportionally();
            return;
        }
        if (e.Alignment is Alignment.Center or Alignment.Right) offset = 0;
        // Caixa mínima de 6em: palavra solta perto da borda (sumário, rótulo) precisa caber, inclusive o marcador de lista.
        double minW = Math.Min(width, Size(e, 11) * 6);
        offset = Math.Min(offset, width - minW);
        double w = e.Type switch
        {
            ElementType.Quote => Math.Max(Math.Min(b.Width, width - offset), minW),
            ElementType.Table => Math.Max(Math.Min(b.Width, width - offset), minW), // mantém a largura (o texto quebra nas células), mas não menos que 6em
            _ => width - offset,
        };
        Render(Style(c.PaddingLeft((float)offset).Width((float)w), e), e, validPages, emitLinks);
    }

    // Família parecida com a do original, só entre as disponíveis: pedir uma que não existe derruba a geração do PDF.
    // Sem serifa fica a padrão do QuestPDF (Lato).
    static readonly string[] SerifFamilies = ["Liberation Serif", "Times New Roman"], MonoFamilies = ["Liberation Mono", "Consolas", "Courier New"];
    static readonly Lazy<HashSet<string>> Available = new(() =>
    {
        var names = FontManager.GetRegisteredFonts().Select(f => f.FamilyName).ToList();
        if (QuestPDF.Settings.UseSystemFonts) names.AddRange(FontManager.GetSystemFonts().Select(f => f.FamilyName));
        return new(names, StringComparer.OrdinalIgnoreCase);
    });

    internal static string? Family(Element e, ISet<string> available) =>
        (e.Type == ElementType.Code ? MonoFamilies : e.Serif ? SerifFamilies : []).FirstOrDefault(available.Contains);

    // Família e entrelinha do original para tudo dentro do bloco (texto, itens de lista, células).
    static IContainer Style(IContainer c, Element e)
    {
        var family = Family(e, Available.Value);
        return c.DefaultTextStyle(s =>
        {
            if (e.LineHeight > 0) s = s.LineHeight((float)e.LineHeight);
            return family != null ? s.FontFamily(family) : s;
        });
    }

    // Espaço entre os parágrafos/itens de um lote: o vão medido no original menos a folga da linha (ver Slack).
    static float Spacing(Element e, float fallback) =>
        e.ParagraphGap > 0 ? (float)Math.Max(0, e.ParagraphGap - Slack(e)) : fallback;

    static void Render(IContainer c, Element e, int validPages, bool emitLinks)
    {
        switch (e.Type)
        {
            case ElementType.Heading1: RenderTextBlock(c, e, 22, true, false, validPages, emitLinks); break;
            case ElementType.Heading2: RenderTextBlock(c, e, 17, true, false, validPages, emitLinks); break;
            case ElementType.Heading3: RenderTextBlock(c, e, 13, true, false, validPages, emitLinks); break;
            case ElementType.Paragraph: RenderTextBlock(c, e, 11, false, false, validPages, emitLinks); break;
            case ElementType.Quote: RenderTextBlock(c, e, 10.5, false, true, validPages, emitLinks); break;
            case ElementType.Caption: RenderTextBlock(c, e, 9, false, true, validPages, emitLinks); break;
            case ElementType.Code: c.Background(Colors.Grey.Lighten4).Padding(4).Text(e.Text).FontSize(Size(e, 8.5)).AlignLeft(); break;
            case ElementType.ListItem:
                c.Column(col =>
                {
                    col.Spacing(Spacing(e, 3));
                    foreach (var line in Lines(e.Text))
                    {
                        var m = PdfReader.Bullet.Match(line);
                        var content = m.Success ? line[m.Length..] : line;
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(Size(e, 11) * 2).Text(m.Success ? m.Value.Trim() : "•").FontSize(Size(e, 11));
                            r.RelativeItem().Text(t => WriteParagraph(t, content, e, Size(e, 11), Alignment.Left, false, false, validPages, emitLinks));
                        });
                    }
                });
                break;
            case ElementType.GlossaryEntry:
                c.Column(col =>
                {
                    col.Spacing(Spacing(e, 4));
                    foreach (var line in Lines(e.Text))
                    {
                        var i = line.IndexOf(": ");
                        col.Item().Text(t =>
                        {
                            t.Justify(); t.DefaultTextStyle(s => s.FontSize(Size(e, 11)));
                            if (i > 0) t.Span(line[..(i + 1)]).Bold();
                            t.Span(i > 0 ? line[(i + 1)..] : line);
                        });
                    }
                });
                break;
            case ElementType.Table:
                var cells = e.Text.Split('\n');
                c.Table(t =>
                {
                    t.ColumnsDefinition(cd => { foreach (var w in e.Columns!) cd.RelativeColumn((float)w); });
                    for (int k = 0; k < cells.Length; k++)
                    {
                        bool head = e.HeaderRow && k < e.Columns!.Length;
                        t.Cell().Border(.5f).Padding(3).Text(td => WriteParagraph(td, cells[k], e, Size(e, 9), Alignment.Left, head, false, validPages, emitLinks));
                    }
                });
                break;
            default: RenderTextBlock(c, e, 11, false, false, validPages, emitLinks); break;
        }
    }

    static float Size(Element e, double fallback) => (float)(e.FontSize > 0 ? e.FontSize : fallback);

    // Parágrafos de um lote vêm separados por linha em branco; cada um vira um item de Column com o espaço do original
    // (Spacing) em vez de uma linha vazia inteira. Column e não ParagraphSpacing: este acrescenta mais do que o pedido.
    static void RenderTextBlock(IContainer c, Element e, double fallback, bool baseBold, bool baseItalic, int validPages, bool emitLinks) => c.Column(col =>
    {
        float size = Size(e, fallback);
        col.Spacing(Spacing(e, .4f * size));
        foreach (var p in Regex.Split(e.Text, @"\n\s*\n"))
            col.Item().Text(t => WriteParagraph(t, p, e, size, e.Alignment, baseBold, baseItalic, validPages, emitLinks));
    });

    static void WriteParagraph(TextDescriptor t, string text, Element e, float fontSize, Alignment alignment,
        bool baseBold, bool baseItalic, int validPages, bool emitLinks)
    {
        t.DefaultTextStyle(s => s.FontSize(fontSize));
        Aligned(t, alignment);
        foreach (var run in ParseInline(text, e.HasMarkup, e.InlineLinks, e.Link))
        {
            if (run.Text.Length == 0) continue;
            bool bold = baseBold || e.Bold || run.Bold;
            bool italic = baseItalic || e.Italic || run.Italic;
            TextSpanDescriptor span;
            if (emitLinks && run.Link?.TargetPage is { } tp && tp >= 1 && tp <= validPages)
                span = t.SectionLink(run.Text, $"page-{tp}");
            else if (emitLinks && !string.IsNullOrEmpty(run.Link?.Uri))
                span = t.Hyperlink(run.Text, run.Link.Uri);
            else
                span = t.Span(run.Text);

            if (bold) span.Bold();
            if (italic) span.Italic();
            if (run.Link?.Color is { } color) span.FontColor(color);
            if (run.Link?.Underline == true) span.Underline();
        }
    }

    static readonly Regex InlineLinkRx = new(@"\[([^\[\]\n]+)\]\(lnk:(\d+)\)");
    static readonly Regex EmphasisRx = new(@"\*\*\*(?=\S)(.+?)(?<=\S)\*\*\*|\*\*(?=\S)(.+?)(?<=\S)\*\*|(?<!\*)\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\*)", RegexOptions.Singleline);

    /// <summary>Converte marcação inline (**negrito**, *itálico*, ***ambos*** e [texto](lnk:N)) em runs estilizados.
    /// Quando hasMarkup é false, retorna o texto literalmente sem interpretar asteriscos ou colchetes.</summary>
    internal static List<TextRun> ParseInline(string text, bool hasMarkup, List<ElementLink>? inlineLinks, ElementLink? defaultLink = null)
    {
        if (!hasMarkup) return [new TextRun(text, Link: defaultLink)];
        var runs = new List<TextRun>();
        int pos = 0;
        foreach (Match m in InlineLinkRx.Matches(text))
        {
            if (m.Index > pos) AppendEmphasis(runs, text[pos..m.Index], defaultLink);
            int idx = int.Parse(m.Groups[2].Value) - 1;
            var link = inlineLinks != null && idx >= 0 && idx < inlineLinks.Count ? inlineLinks[idx] : defaultLink;
            AppendEmphasis(runs, m.Groups[1].Value, link);
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) AppendEmphasis(runs, text[pos..], defaultLink);
        return runs;
    }

    static void AppendEmphasis(List<TextRun> runs, string segment, ElementLink? link)
    {
        int pos = 0;
        foreach (Match m in EmphasisRx.Matches(segment))
        {
            if (m.Index > pos) runs.Add(new(segment[pos..m.Index], Link: link));
            if (m.Groups[1].Success) runs.Add(new(m.Groups[1].Value, Bold: true, Italic: true, Link: link));
            else if (m.Groups[2].Success) runs.Add(new(m.Groups[2].Value, Bold: true, Link: link));
            else runs.Add(new(m.Groups[3].Value, Italic: true, Link: link));
            pos = m.Index + m.Length;
        }
        if (pos < segment.Length) runs.Add(new(segment[pos..], Link: link));
    }

    // Anexa a árvore de bookmarks (/Outlines) via atualização incremental PDF (§7.5.6) sobre os bytes do QuestPDF:
    // não reserializa nenhuma página/imagem/fonte e preserva 100% dos links internos (SectionLink) e externos (Hyperlink).
    static byte[] AttachBookmarks(byte[] pdfBytes, List<DocumentBookmark> bookmarks, int[] pageStarts)
    {
        using var source = PdfDocument.Open(pdfBytes);
        var pageRefs = CollectPageRefs(source);
        if (pageRefs.Count == 0) return pdfBytes;

        var trailer = source.Structure.Trailer;
        var rootRef = trailer.Root;
        var catalogDict = source.Structure.Catalog.CatalogDictionary;

        // Descobre o offset do xref anterior no fim do PDF original.
        int tailStart = Math.Max(0, pdfBytes.Length - 1024);
        var tail = Encoding.ASCII.GetString(pdfBytes, tailStart, pdfBytes.Length - tailStart);
        var mXref = Regex.Match(tail, @"startxref\s+(\d+)\s+%%EOF", RegexOptions.RightToLeft);
        if (!mXref.Success) return pdfBytes;
        long prevXref = long.Parse(mXref.Groups[1].Value, CultureInfo.InvariantCulture);

        // Monta a árvore de nós filtrando páginas válidas.
        var entries = new List<OutlineEntry>();
        int nextObj = Math.Max(trailer.Size, 1);
        int outlinesRootObj = nextObj++;

        List<OutlineEntry> BuildNodes(List<DocumentBookmark> nodes, int parentObj)
        {
            var list = new List<OutlineEntry>();
            foreach (var n in nodes)
            {
                if (n.Page < 1 || n.Page > pageStarts.Length) continue;
                int destPage = Math.Clamp(pageStarts[n.Page - 1], 1, pageRefs.Count);
                int objNum = nextObj++;
                var entry = new OutlineEntry(objNum, parentObj, n.Title, pageRefs[destPage - 1]);
                entries.Add(entry);
                entry.Children.AddRange(BuildNodes(n.Children, objNum));
                list.Add(entry);
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) list[i].PrevObj = list[i - 1].ObjNum;
                if (i + 1 < list.Count) list[i].NextObj = list[i + 1].ObjNum;
            }
            return list;
        }

        var topNodes = BuildNodes(bookmarks, outlinesRootObj);
        if (topNodes.Count == 0) return pdfBytes;

        int CountAll(List<OutlineEntry> xs) => xs.Sum(x => 1 + CountAll(x.Children));

        using var ms = new MemoryStream(pdfBytes.Length + entries.Count * 200 + 512);
        ms.Write(pdfBytes);
        if (pdfBytes.Length > 0 && pdfBytes[^1] != '\n') ms.WriteByte((byte)'\n');

        var offsets = new Dictionary<int, long>();
        void WriteAscii(string s) => ms.Write(Encoding.ASCII.GetBytes(s));

        // 1) Objeto raiz /Outlines
        offsets[outlinesRootObj] = ms.Position;
        WriteAscii($"{outlinesRootObj} 0 obj\n<< /Type /Outlines /First {topNodes[0].ObjNum} 0 R /Last {topNodes[^1].ObjNum} 0 R /Count {CountAll(topNodes)} >>\nendobj\n");

        // 2) Cada nó de bookmark (título em UTF-16BE com BOM para acentos/Unicode completo)
        foreach (var e in entries)
        {
            offsets[e.ObjNum] = ms.Position;
            var sb = new StringBuilder();
            sb.Append($"{e.ObjNum} 0 obj\n<< /Title {PdfUnicodeHex(e.Title)} /Parent {e.ParentObj} 0 R");
            if (e.PrevObj != null) sb.Append($" /Prev {e.PrevObj} 0 R");
            if (e.NextObj != null) sb.Append($" /Next {e.NextObj} 0 R");
            if (e.Children.Count > 0) sb.Append($" /First {e.Children[0].ObjNum} 0 R /Last {e.Children[^1].ObjNum} 0 R /Count {CountAll(e.Children)}");
            sb.Append($" /Dest [{e.PageRef.ObjectNumber} {e.PageRef.Generation} R /Fit] >>\nendobj\n");
            WriteAscii(sb.ToString());
        }

        // 3) Catálogo atualizado apontando para /Outlines, preservando todas as entradas originais (/Pages, /Names, /Dests...)
        offsets[(int)rootRef.ObjectNumber] = ms.Position;
        var catSb = new StringBuilder();
        catSb.Append($"{rootRef.ObjectNumber} {rootRef.Generation} obj\n<<");
        foreach (var kv in catalogDict.Data)
        {
            if (kv.Key == "Outlines") continue;
            catSb.Append($" /{kv.Key} {SerializePdfToken(kv.Value)}");
        }
        catSb.Append($" /Outlines {outlinesRootObj} 0 R >>\nendobj\n");
        WriteAscii(catSb.ToString());

        // 4) Tabela xref incremental (subseções contíguas ordenadas por número do objeto)
        long xrefPos = ms.Position;
        WriteAscii("xref\n");
        var ordered = offsets.OrderBy(kv => kv.Key).ToList();
        int idx = 0;
        while (idx < ordered.Count)
        {
            int start = ordered[idx].Key;
            int end = idx;
            while (end + 1 < ordered.Count && ordered[end + 1].Key == ordered[end].Key + 1) end++;
            WriteAscii($"{start} {end - idx + 1}\n");
            for (int k = idx; k <= end; k++)
                WriteAscii($"{ordered[k].Value:D10} 00000 n \n");
            idx = end + 1;
        }

        var trSb = new StringBuilder();
        trSb.Append($"trailer\n<< /Size {nextObj} /Root {rootRef.ObjectNumber} {rootRef.Generation} R /Prev {prevXref}");
        if (trailer.Info is IndirectReferenceToken infoRef) trSb.Append($" /Info {infoRef.Data.ObjectNumber} {infoRef.Data.Generation} R");
        trSb.Append($" >>\nstartxref\n{xrefPos}\n%%EOF\n");
        WriteAscii(trSb.ToString());

        return ms.ToArray();
    }

    sealed class OutlineEntry(int objNum, int parentObj, string title, IndirectReference pageRef)
    {
        public int ObjNum { get; } = objNum;
        public int ParentObj { get; } = parentObj;
        public string Title { get; } = title;
        public IndirectReference PageRef { get; } = pageRef;
        public int? PrevObj { get; set; }
        public int? NextObj { get; set; }
        public List<OutlineEntry> Children { get; } = [];
    }

    static List<IndirectReference> CollectPageRefs(PdfDocument doc)
    {
        var refs = new List<IndirectReference>();
        void Walk(IndirectReference nodeRef)
        {
            if (!DirectObjectFinder.TryGet(new IndirectReferenceToken(nodeRef), doc.Structure.TokenScanner, out DictionaryToken? dict)) return;
            if (dict.TryGet(NameToken.Type, out NameToken t) && t.Equals(NameToken.Page)) { refs.Add(nodeRef); return; }
            if (dict.TryGet(NameToken.Kids, doc.Structure.TokenScanner, out ArrayToken? kids))
                foreach (var k in kids.Data.OfType<IndirectReferenceToken>()) Walk(k.Data);
        }
        if (doc.Structure.Catalog.CatalogDictionary.TryGet(NameToken.Pages, out IndirectReferenceToken pagesRef))
            Walk(pagesRef.Data);
        return refs;
    }

    static string PdfUnicodeHex(string text)
    {
        var bytes = Encoding.BigEndianUnicode.GetBytes(text);
        var sb = new StringBuilder(bytes.Length * 2 + 6);
        sb.Append("<FEFF");
        foreach (var b in bytes) sb.Append(b.ToString("X2"));
        sb.Append('>');
        return sb.ToString();
    }

    static string SerializePdfToken(IToken token) => token switch
    {
        IndirectReferenceToken r => $"{r.Data.ObjectNumber} {r.Data.Generation} R",
        NameToken n => $"/{n.Data}",
        NumericToken num => num.Data.ToString(CultureInfo.InvariantCulture),
        BooleanToken b => b.Data ? "true" : "false",
        NullToken => "null",
        StringToken s => PdfUnicodeHex(s.Data),
        HexToken h => $"<{Convert.ToHexString(h.Bytes.ToArray())}>",
        ArrayToken a => $"[{string.Join(" ", a.Data.Select(SerializePdfToken))}]",
        DictionaryToken d => $"<< {string.Join(" ", d.Data.Select(kv => $"/{kv.Key} {SerializePdfToken(kv.Value)}"))} >>",
        _ => "null",
    };

    static void Aligned(TextDescriptor t, Alignment a)
    {
        switch (a)
        {
            case Alignment.Center: t.AlignCenter(); break;
            case Alignment.Right: t.AlignRight(); break;
            case Alignment.Left: t.AlignLeft(); break;
            default: t.Justify(); break;
        }
    }

    internal static IEnumerable<string> Lines(string s) => s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
}
