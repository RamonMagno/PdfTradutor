using System.Text.RegularExpressions;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Documents;
using QuestPDF.Drawing;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PdfTranslator.Infrastructure.Pdf;

/// <summary>
/// Gera o PDF traduzido (QuestPDF): uma página por página do original, do mesmo tamanho, com cada bloco na posição original
/// (<see cref="Element.Box"/>). O texto traduzido costuma ser maior, então a página tem folga: o conteúdo desce e pode ocupar
/// metade da margem de baixo; se ainda não couber, a página toda é reduzida em passos até 80% (<see cref="Scales"/>); o que
/// ainda sobrar continua numa página extra do mesmo tamanho. Notas de rodapé ficam presas embaixo (Footer).
/// Página que o QuestPDF não consegue montar (algo que não cabe em página nenhuma) cai para um layout mais simples
/// (<see cref="Layout"/>), para uma página ruim não derrubar o livro inteiro.
/// </summary>
public class PdfWriter : IPdfWriter
{
    internal static readonly float[] Scales = [1f, .95f, .9f, .85f, .8f];

    /// <summary>Positioned: cada bloco no lugar e notas no Footer. NotesInBody: notas no fim do texto (o Footer não continua
    /// na página seguinte, então notas altas demais não cabem nele). Simple: blocos empilhados na largura toda, sem os vãos
    /// do original, notas no fim; tudo pode continuar na página seguinte.</summary>
    internal enum Layout { Positioned, NotesInBody, Simple }

    public byte[] Write(List<DocumentPage> pages)
    {
        var fits = pages.Select((p, i) => FitPage(p, i + 1)).ToList();
        try { return Document.Create(doc => { for (int i = 0; i < pages.Count; i++) { var k = i; doc.Page(pg => Page(pg, pages[k], fits[k])); } }).GeneratePdf(); }
        catch (DocumentLayoutException e) { throw Unbuildable("o PDF traduzido", e); }
    }

    static (float, Layout) FitPage(DocumentPage p, int number)
    {
        try { return Fit(p); }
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
        foreach (var layout in new[] { Layout.Positioned, Layout.NotesInBody })
        {
            if (layout == Layout.NotesInBody && !p.Elements.Any(e => e.Type == ElementType.Footnote)) continue;
            try
            {
                foreach (var s in Scales) if (PageCount(p, (s, layout)) == 1) return (s, layout);
                return (Scales[^1], layout);
            }
            catch (DocumentLayoutException) { }
        }
        PageCount(p, (1f, Layout.Simple));
        return (1f, Layout.Simple);
    }

    static int PageCount(DocumentPage p, (float, Layout) fit)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(Document.Create(doc => doc.Page(pg => Page(pg, p, fit))).GeneratePdf());
        return pdf.NumberOfPages;
    }

    static void Page(PageDescriptor pg, DocumentPage p, (float Scale, Layout Layout) fit)
    {
        var body = p.Elements.Where(e => e.Type != ElementType.Footnote).ToList();
        var notes = p.Elements.Where(e => e.Type == ElementType.Footnote).ToList();
        var boxes = p.Elements.Select(e => e.Box!).ToList();
        // Área do texto: margens do corpo do livro, alargadas se algum bloco (imagem, título) passa delas.
        double left = Math.Clamp(boxes.Select(b => b.Left).Append(p.MarginLeft).Min(), 0, p.Width / 2);
        double right = Math.Clamp(boxes.Select(b => b.Right).Append(p.MarginRight).Max(), p.Width / 2, p.Width);
        double bottom = Math.Clamp((boxes.Count > 0 ? boxes.Min(b => b.Bottom) : 36) / 2, 18, 72); // margem de baixo flexível

        pg.Size((float)p.Width, (float)p.Height, Unit.Point);
        pg.MarginTop(0);
        pg.MarginBottom((float)bottom);
        pg.MarginLeft((float)left);
        pg.MarginRight((float)(p.Width - right));
        pg.DefaultTextStyle(s => s.FontSize(11));
        bool notesInFooter = fit.Layout == Layout.Positioned;
        pg.Content().Scale(fit.Scale).Column(col =>
        {
            if (fit.Layout == Layout.Simple) foreach (var e in body) Simple(col.Item().PaddingTop(4), e);
            else Place(col, body, left, right - left, p.Height);
            if (!notesInFooter) Notes(col.Item().PaddingTop(8), notes);
        });
        pg.Footer().Column(col =>
        {
            if (notesInFooter) Notes(col.Item(), notes);
            col.Item().AlignCenter().Text(t => t.CurrentPageNumber().FontSize(8));
        });
    }

    static void Notes(IContainer c, List<Element> notes) => c.Column(col =>
    {
        if (notes.Count > 0) col.Item().PaddingTop(4).Width(120).LineHorizontal(0.5f);
        foreach (var n in notes) Text(Style(col.Item(), n), n, 8.5, t => Aligned(t, n.Alignment));
    });

    // Layout de emergência: o bloco na largura toda, sem posição nem vão do original.
    static void Simple(IContainer c, Element e)
    {
        if (e.Type == ElementType.Image) c.MaxHeight((float)e.Box!.Height).Image(e.Image!).FitArea();
        else Render(Style(c, e), e);
    }

    // Empilha os elementos mantendo o espaço vertical original entre eles, seguindo o mesmo XY-cut do PdfReader: colunas viram
    // uma Row (cada coluna na sua posição X, empilhada do mesmo jeito); faixas horizontais se empilham. O que não dá para cortar
    // vai por linhas: elementos na mesma altura (imagem ao lado do texto, sumário) ficam lado a lado.
    static void Place(ColumnDescriptor col, List<Element> items, double x0, double width, double prevBottom)
    {
        var parts = PdfReader.Cut(items, e => e.Box!, out var vertical);
        if (parts.Count > 1)
        {
            if (vertical) Columns(col, parts, x0, width, prevBottom);
            else foreach (var part in parts) { Place(col, part, x0, width, prevBottom); prevBottom = part.Min(e => e.Box!.Bottom); }
            return;
        }
        foreach (var row in Rows(items))
        {
            var groups = Groups(row);
            if (groups.Count > 1) Columns(col, groups, x0, width, prevBottom);
            else
            {
                var gap = (float)Math.Max(0, prevBottom - row.Max(e => e.Box!.Top) - Slack(row));
                for (int k = 0; k < row.Count; k++) Block(col.Item().PaddingTop(k == 0 ? gap : 0), row[k], x0, width);
            }
            prevBottom = row.Min(e => e.Box!.Bottom);
        }
    }

    // O PdfReader mede a caixa das letras (da linha de base ao topo das maiúsculas, ~0,7 do tamanho); o QuestPDF desenha a
    // linha inteira (entrelinha × tamanho). Descontar a diferença do vão original põe as linhas de base no lugar; sem isso
    // cada bloco desce um pouco e o espaço entre blocos fica maior que no original. Imagem e tabela não têm folga.
    // shortcut: a caixa do OCR inclui as descendentes, então lá o desconto fica um pouco maior; medir se o espaço apertar.
    static double Slack(Element e) =>
        e.Type is ElementType.Image or ElementType.Table ? 0 : Math.Max(0, ((e.LineHeight > 0 ? e.LineHeight : 1.2) - .7) * Size(e, 11));

    static double Slack(IEnumerable<Element> next) => next.Max(Slack);

    // Grupos lado a lado numa Row. Cada grupo conta o espaço a partir do topo do conjunto: coluna que começa mais abaixo fica mais abaixo.
    // A folga já descontada na Row volta para dentro dos grupos (top + slack), senão a coluna de baixo seria descontada duas vezes.
    static void Columns(ColumnDescriptor col, List<List<Element>> groups, double x0, double width, double prevBottom)
    {
        // Coluna estreita demais para o que tem dentro (rótulo de diagrama, marcador de lista) não monta: empilha os grupos.
        if (groups.Any(g => Math.Min(g.Max(e => e.Box!.Right), x0 + width) - Math.Max(g.Min(e => e.Box!.Left), x0) < g.Max(MinWidth)))
        {
            foreach (var g in groups) { Place(col, g, x0, width, prevBottom); prevBottom = g.Min(e => e.Box!.Bottom); }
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
                r.ConstantItem((float)(gr - gl)).Column(c => Place(c, g, gl, gr - gl, top + slack));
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

    // Um elemento dentro da faixa [x0, x0+width], na sua posição X. O texto vai até a borda direita (traduzido cresce),
    // exceto citação, que mantém o recuo da direita. Centralizado/à direita usa a faixa toda para alinhar como no original.
    static void Block(IContainer c, Element e, double x0, double width)
    {
        var b = e.Box!;
        double offset = Math.Clamp(b.Left - x0, 0, width - 1);
        if (e.Type == ElementType.Image)
        {
            c.PaddingLeft((float)offset).Width((float)Math.Min(b.Width, width - offset)).MaxHeight((float)b.Height).Image(e.Image!).FitArea();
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
        Render(Style(c.PaddingLeft((float)offset).Width((float)w), e), e);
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

    static void Render(IContainer c, Element e)
    {
        switch (e.Type)
        {
            case ElementType.Heading1: Text(c, e, 22, t => Aligned(t.Bold(), e.Alignment)); break;
            case ElementType.Heading2: Text(c, e, 17, t => Aligned(t.Bold(), e.Alignment)); break;
            case ElementType.Heading3: Text(c, e, 13, t => Aligned(t.Bold(), e.Alignment)); break;
            case ElementType.Paragraph: Text(c, e, 11, t => Aligned(t, e.Alignment)); break;
            case ElementType.Quote: Text(c, e, 10.5, t => Aligned(t.Italic(), e.Alignment)); break;
            case ElementType.Caption: Text(c, e, 9, t => Aligned(t.Italic(), e.Alignment)); break;
            case ElementType.Code: c.Background(Colors.Grey.Lighten4).Padding(4).Text(e.Text).FontSize(Size(e, 8.5)).AlignLeft(); break;
            case ElementType.ListItem:
                c.Column(col =>
                {
                    col.Spacing(Spacing(e, 3));
                    foreach (var line in Lines(e.Text))
                    {
                        var m = PdfReader.Bullet.Match(line);
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(Size(e, 11) * 2).Text(m.Success ? m.Value.Trim() : "•").FontSize(Size(e, 11));
                            r.RelativeItem().Text(m.Success ? line[m.Length..] : line).FontSize(Size(e, 11));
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
                        var text = t.Cell().Border(.5f).Padding(3).Text(cells[k]).FontSize(Size(e, 9));
                        if (e.HeaderRow && k < e.Columns!.Length) text.Bold();
                    }
                });
                break;
            default: Text(c, e, 11); break;
        }
    }

    static float Size(Element e, double fallback) => (float)(e.FontSize > 0 ? e.FontSize : fallback);
    // Parágrafos de um lote vêm separados por linha em branco; cada um vira um item de Column com o espaço do original
    // (Spacing) em vez de uma linha vazia inteira. Column e não ParagraphSpacing: este acrescenta mais do que o pedido.
    static void Text(IContainer c, Element e, double fallback, Action<TextBlockDescriptor>? style = null) => c.Column(col =>
    {
        col.Spacing(Spacing(e, .4f * Size(e, fallback)));
        foreach (var p in Regex.Split(e.Text, @"\n\s*\n"))
            style?.Invoke(col.Item().Text(p).FontSize(Size(e, fallback)));
    });

    static void Aligned(TextBlockDescriptor t, Alignment a)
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
