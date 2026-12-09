using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Documents;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace PdfTranslator.Infrastructure.Pdf;

/// <summary>
/// Gera o PDF traduzido (QuestPDF): uma página por página do original, do mesmo tamanho, com cada bloco na posição original
/// (<see cref="Element.Box"/>). O texto traduzido costuma ser maior, então a página tem folga: o conteúdo desce e pode ocupar
/// metade da margem de baixo; se ainda não couber, a página toda é reduzida em passos até 80% (<see cref="Scales"/>); o que
/// ainda sobrar continua numa página extra do mesmo tamanho. Notas de rodapé ficam presas embaixo (Footer), e numeração de
/// página só entra quando o original tinha numeração. Links internos (SectionLink), externos (Hyperlink), formatação inline
/// (**negrito** / *itálico*) e bookmarks laterais (Outlines) são preservados.
/// Partes: posicionamento dos blocos (este arquivo), texto (PdfWriter.Text.cs) e bookmarks (PdfWriter.Bookmarks.cs).
/// </summary>
public partial class PdfWriter : IPdfWriter
{
    internal static readonly float[] Scales = [1f, .95f, .9f, .85f, .8f];

    const double DefaultFontSize = 11;
    const double DefaultLineHeight = 1.2;
    const double CapHeightRatio = .7; // a caixa do PdfPig vai da linha de base ao topo das maiúsculas
    const double MinBottomMargin = 18;
    const double MaxBottomMargin = 72;
    const double FallbackContentBottom = 36;

    /// <summary>Positioned: cada bloco no lugar e notas no Footer. NotesInBody: notas no fim do texto (o Footer não continua
    /// na página seguinte, então notas altas demais não cabem nele). Simple: blocos empilhados na largura toda, sem os vãos
    /// do original, notas no fim; tudo pode continuar na página seguinte.</summary>
    internal enum Layout { Positioned, NotesInBody, Simple }

    /// <summary>
    /// O que vale para a página inteira durante a montagem. MaxImageHeight = altura útil da página.
    /// ValidPages = páginas do documento que podem ser alvo de link interno. EmitLinks = falso nas medições (página sozinha).
    /// </summary>
    record RenderContext(double MaxImageHeight, int ValidPages, bool EmitLinks);

    public byte[] Write(DocumentContent document)
    {
        var pages = document.Pages;
        var fits = pages.Select((page, index) => FitPage(page, pageNumber: index + 1)).ToList();

        // Uma página do original pode virar mais de uma no PDF traduzido; os bookmarks apontam para a primeira.
        var firstOutputPage = new int[pages.Count];
        int nextOutputPage = 1;
        for (int index = 0; index < pages.Count; index++)
        {
            firstOutputPage[index] = nextOutputPage;
            nextOutputPage += fits[index].PageCount;
        }

        byte[] pdfBytes;
        try
        {
            pdfBytes = Document.Create(container =>
            {
                for (int index = 0; index < pages.Count; index++)
                {
                    var page = pages[index];
                    var fit = fits[index];
                    int originalPageNumber = index + 1;
                    container.Page(descriptor =>
                        ComposePage(descriptor, page, fit.Scale, fit.Layout, originalPageNumber, validPages: pages.Count, emitLinks: true));
                }
            }).GeneratePdf();
        }
        catch (DocumentLayoutException exception)
        {
            throw Unbuildable("o PDF traduzido", exception);
        }

        return document.Bookmarks.Count > 0
            ? AttachBookmarks(pdfBytes, document.Bookmarks, firstOutputPage)
            : pdfBytes;
    }

    internal byte[] Write(List<DocumentPage> pages) => Write(new DocumentContent(pages, []));

    static (float Scale, Layout Layout, int PageCount) FitPage(DocumentPage page, int pageNumber)
    {
        try
        {
            return FitWithPageCount(page);
        }
        catch (DocumentLayoutException exception)
        {
            throw Unbuildable($"a página {pageNumber} do PDF traduzido", exception);
        }
    }

    // Os trechos já estão salvos: "Retomar" só remonta o PDF, não traduz de novo.
    static DomainException Unbuildable(string what, Exception inner) =>
        new($"Não foi possível montar {what}: há um bloco que não cabe na página. A tradução está salva; use \"Retomar\" depois de atualizar o app.", inner);

    // Mede de verdade: gera a página sozinha em cada escala e fica com a primeira que cabe em 1 página.
    // A fonte e a entrelinha do QuestPDF não são as do original, então contar caracteres não basta.
    // Layout que não monta (DocumentLayoutException) passa para o seguinte; o Simple só falha se um bloco sozinho não cabe.
    internal static (float Scale, Layout Layout) Fit(DocumentPage page)
    {
        var (scale, layout, _) = FitWithPageCount(page);
        return (scale, layout);
    }

    static (float Scale, Layout Layout, int PageCount) FitWithPageCount(DocumentPage page)
    {
        bool hasFootnotes = page.Elements.Any(element => element.Type == ElementType.Footnote);

        foreach (var layout in new[] { Layout.Positioned, Layout.NotesInBody })
        {
            if (layout == Layout.NotesInBody && !hasFootnotes)
            {
                continue;
            }

            try
            {
                int pageCount = 1;
                foreach (var scale in Scales)
                {
                    pageCount = CountPages(page, scale, layout);
                    if (pageCount == 1)
                    {
                        return (scale, layout, 1);
                    }
                }

                return (Scales[^1], layout, pageCount);
            }
            catch (DocumentLayoutException)
            {
                // Este layout não monta: tenta o próximo.
            }
        }

        return (1f, Layout.Simple, CountPages(page, 1f, Layout.Simple));
    }

    static int CountPages(DocumentPage page, float scale, Layout layout)
    {
        var pdfBytes = Document.Create(container =>
                container.Page(descriptor =>
                    ComposePage(descriptor, page, scale, layout, originalPageNumber: 1, validPages: 0, emitLinks: false)))
            .GeneratePdf();

        using var pdf = PdfDocument.Open(pdfBytes);
        return pdf.NumberOfPages;
    }

    static void ComposePage(
        PageDescriptor descriptor,
        DocumentPage page,
        float scale,
        Layout layout,
        int originalPageNumber,
        int validPages,
        bool emitLinks)
    {
        var bodyElements = page.Elements.Where(element => element.Type != ElementType.Footnote).ToList();
        var footnotes = page.Elements.Where(element => element.Type == ElementType.Footnote).ToList();
        var boxes = page.Elements.Select(element => element.Box!).ToList();
        bool notesInFooter = layout == Layout.Positioned;
        bool hasFooter = (notesInFooter && footnotes.Count > 0) || page.HasPageNumber;

        // Área do texto: margens do corpo do livro, alargadas se algum bloco (imagem, título) passa delas.
        double left = Math.Clamp(boxes.Select(box => box.Left).Append(page.MarginLeft).Min(), 0, page.Width / 2);
        double right = Math.Clamp(boxes.Select(box => box.Right).Append(page.MarginRight).Max(), page.Width / 2, page.Width);
        double contentWidth = Math.Max(1, right - left);

        double lowestContent = boxes.Count > 0 ? boxes.Min(box => box.Bottom) : FallbackContentBottom;
        // Sem rodapé (nem notas nem numeração): permite capa full-bleed até a borda inferior (bottom = 0).
        double bottomMargin = !hasFooter && lowestContent < MinBottomMargin
            ? Math.Max(0, lowestContent)
            : Math.Clamp(lowestContent / 2, MinBottomMargin, MaxBottomMargin);

        var context = new RenderContext(
            MaxImageHeight: Math.Max(1, page.Height - bottomMargin),
            validPages,
            emitLinks);

        descriptor.Size((float)page.Width, (float)page.Height, Unit.Point);
        descriptor.MarginTop(0);
        descriptor.MarginBottom((float)bottomMargin);
        descriptor.MarginLeft((float)left);
        descriptor.MarginRight((float)(page.Width - right));
        descriptor.DefaultTextStyle(style => style.FontSize((float)DefaultFontSize));

        IContainer content = emitLinks
            ? descriptor.Content().Section($"page-{originalPageNumber}")
            : descriptor.Content();

        content.Scale(scale).Column(column =>
        {
            if (layout == Layout.Simple)
            {
                foreach (var element in bodyElements)
                {
                    RenderStacked(column.Item().PaddingTop(4), element, contentWidth, context);
                }
            }
            else
            {
                Place(column, bodyElements, left, contentWidth, previousBottom: page.Height, context);
            }

            if (!notesInFooter)
            {
                RenderFootnotes(column.Item().PaddingTop(8), footnotes, context);
            }
        });

        if (hasFooter)
        {
            descriptor.Footer().Column(column =>
            {
                if (notesInFooter)
                {
                    RenderFootnotes(column.Item(), footnotes, context);
                }

                if (page.HasPageNumber)
                {
                    column.Item().AlignCenter().Text(text => text.CurrentPageNumber().FontSize(8));
                }
            });
        }
    }

    // Layout de emergência: o bloco na largura toda, sem posição nem vão do original.
    static void RenderStacked(IContainer container, Element element, double contentWidth, RenderContext context)
    {
        if (element.Type == ElementType.Image)
        {
            var (width, height) = ImageSize(element.Box!, contentWidth, context.MaxImageHeight);
            container.Width(width).Height(height).Image(element.Image!).FitUnproportionally();
        }
        else
        {
            Render(Style(container, element), element, context);
        }
    }

    // Empilha os elementos mantendo o espaço vertical original entre eles, seguindo o mesmo XY-cut do PdfReader: colunas viram
    // uma Row (cada coluna na sua posição X, empilhada do mesmo jeito); faixas horizontais se empilham. O que não dá para cortar
    // vai por linhas: elementos na mesma altura (imagem ao lado do texto, sumário) ficam lado a lado.
    static void Place(
        ColumnDescriptor column,
        List<Element> items,
        double regionLeft,
        double regionWidth,
        double previousBottom,
        RenderContext context)
    {
        var parts = PdfReader.Cut(items, element => element.Box!, out var isVerticalCut);
        if (parts.Count > 1)
        {
            if (isVerticalCut)
            {
                PlaceSideBySide(column, parts, regionLeft, regionWidth, previousBottom, context);
            }
            else
            {
                PlaceStacked(column, parts, regionLeft, regionWidth, previousBottom, context);
            }

            return;
        }

        foreach (var row in Rows(items))
        {
            var groups = Groups(row);
            if (groups.Count > 1)
            {
                PlaceSideBySide(column, groups, regionLeft, regionWidth, previousBottom, context);
            }
            else
            {
                float gap = (float)Math.Max(0, previousBottom - row.Max(element => element.Box!.Top) - MaxSlack(row));
                for (int index = 0; index < row.Count; index++)
                {
                    float topPadding = index == 0 ? gap : 0;
                    PlaceElement(column.Item().PaddingTop(topPadding), row[index], regionLeft, regionWidth, context);
                }
            }

            previousBottom = row.Min(element => element.Box!.Bottom);
        }
    }

    /// <summary>Uma parte abaixo da outra, cada uma medindo o vão a partir da base da anterior.</summary>
    static void PlaceStacked(
        ColumnDescriptor column,
        List<List<Element>> parts,
        double regionLeft,
        double regionWidth,
        double previousBottom,
        RenderContext context)
    {
        foreach (var part in parts)
        {
            Place(column, part, regionLeft, regionWidth, previousBottom, context);
            previousBottom = part.Min(element => element.Box!.Bottom);
        }
    }

    // O PdfReader mede a caixa das letras (da linha de base ao topo das maiúsculas, ~0,7 do tamanho); o QuestPDF desenha a
    // linha inteira (entrelinha × tamanho). Descontar a diferença do vão original põe as linhas de base no lugar; sem isso
    // cada bloco desce um pouco e o espaço entre blocos fica maior que no original. Imagem e tabela não têm folga.
    static double Slack(Element element)
    {
        if (element.Type is ElementType.Image or ElementType.Table)
        {
            return 0;
        }

        double lineHeight = element.LineHeight > 0 ? element.LineHeight : DefaultLineHeight;
        return Math.Max(0, (lineHeight - CapHeightRatio) * FontSize(element, DefaultFontSize));
    }

    static double MaxSlack(IEnumerable<Element> elements) => elements.Max(Slack);

    // Grupos lado a lado numa Row. Cada grupo conta o espaço a partir do topo do conjunto: coluna que começa mais abaixo fica mais abaixo.
    // A folga já descontada na Row volta para dentro dos grupos (top + slack), senão a coluna de baixo seria descontada duas vezes.
    static void PlaceSideBySide(
        ColumnDescriptor column,
        List<List<Element>> groups,
        double regionLeft,
        double regionWidth,
        double previousBottom,
        RenderContext context)
    {
        double regionRight = regionLeft + regionWidth;

        // Coluna estreita demais para o que tem dentro (rótulo de diagrama, marcador de lista) não monta: empilha os grupos.
        bool anyGroupTooNarrow = groups.Any(group =>
        {
            double visibleWidth = Math.Min(group.Max(element => element.Box!.Right), regionRight)
                - Math.Max(group.Min(element => element.Box!.Left), regionLeft);
            return visibleWidth < group.Max(MinWidth);
        });
        if (anyGroupTooNarrow)
        {
            PlaceStacked(column, groups, regionLeft, regionWidth, previousBottom, context);
            return;
        }

        double groupsTop = groups.Max(group => group.Max(element => element.Box!.Top));
        double slack = MaxSlack(groups.SelectMany(group => group));
        float topPadding = (float)Math.Max(0, previousBottom - groupsTop - slack);

        column.Item().PaddingTop(topPadding).Row(row =>
        {
            double cursorX = regionLeft;
            foreach (var group in groups)
            {
                double groupLeft = Math.Max(group.Min(element => element.Box!.Left), cursorX);
                double groupRight = Math.Min(group.Max(element => element.Box!.Right), regionRight);
                if (groupRight - groupLeft < 1)
                {
                    continue;
                }

                if (groupLeft > cursorX)
                {
                    row.ConstantItem((float)(groupLeft - cursorX)); // espaço vazio até a coluna
                }

                double groupWidth = groupRight - groupLeft;
                row.ConstantItem((float)groupWidth).Column(groupColumn =>
                    Place(groupColumn, group, groupLeft, groupWidth, groupsTop + slack, context));
                cursorX = groupRight;
            }
        });
    }

    // Largura mínima para o bloco montar: uma letra; lista (marcador de 2em), código e tabela (padding das células) pedem mais.
    static double MinWidth(Element element)
    {
        bool needsExtraWidth = element.Type is ElementType.ListItem or ElementType.Code or ElementType.Table;
        return FontSize(element, DefaultFontSize) * (needsExtraWidth ? 3 : 1);
    }

    // Mesma regra do PdfReader.RowOrder: blocos que se sobrepõem em mais de metade da altura menor estão na mesma linha.
    internal static List<List<Element>> Rows(List<Element> items)
    {
        var rows = new List<List<Element>>();
        foreach (var element in items)
        {
            if (rows.Count > 0 && PdfReader.SameRow(rows[^1][0].Box!, element.Box!))
            {
                rows[^1].Add(element);
            }
            else
            {
                rows.Add([element]);
            }
        }

        return rows;
    }

    // Separa uma linha em grupos que se sobrepõem na horizontal (cada coluna vira um grupo), da esquerda para a direita.
    internal static List<List<Element>> Groups(List<Element> row)
    {
        var groups = new List<List<Element>>();
        foreach (var element in row.OrderBy(element => element.Box!.Left))
        {
            bool overlapsLastGroup = groups.Count > 0 && element.Box!.Left < groups[^1].Max(member => member.Box!.Right);
            if (overlapsLastGroup)
            {
                groups[^1].Add(element);
            }
            else
            {
                groups.Add([element]);
            }
        }

        // Volta para a ordem de leitura dentro de cada grupo.
        return groups.Select(group => row.Where(group.Contains).ToList()).ToList();
    }

    // Dimensões finais da imagem mantendo a proporção exata desenhada na caixa do PDF original (box.Width × box.Height).
    static (float Width, float Height) ImageSize(Box box, double availableWidth, double availableHeight)
    {
        double width = Math.Min(box.Width, Math.Max(1, availableWidth));
        double height = box.Width > 0 ? box.Height * (width / box.Width) : box.Height;

        if (height > availableHeight && height > 0)
        {
            double shrink = availableHeight / height;
            width *= shrink;
            height = availableHeight;
        }

        return ((float)Math.Max(1, width), (float)Math.Max(1, height));
    }

    // Um elemento dentro da faixa [regionLeft, regionLeft + regionWidth], na sua posição X. O texto vai até a borda direita
    // (traduzido cresce), exceto citação, que mantém o recuo da direita. Centralizado/à direita usa a faixa toda para alinhar
    // como no original.
    static void PlaceElement(IContainer container, Element element, double regionLeft, double regionWidth, RenderContext context)
    {
        var box = element.Box!;
        double offset = Math.Clamp(box.Left - regionLeft, 0, regionWidth - 1);

        if (element.Type == ElementType.Image)
        {
            var (imageWidth, imageHeight) = ImageSize(box, regionWidth - offset, context.MaxImageHeight);
            container.PaddingLeft((float)offset).Width(imageWidth).Height(imageHeight).Image(element.Image!).FitUnproportionally();
            return;
        }

        if (element.Alignment is Alignment.Center or Alignment.Right)
        {
            offset = 0;
        }

        // Caixa mínima de 6em: palavra solta perto da borda (sumário, rótulo) precisa caber, inclusive o marcador de lista.
        double minWidth = Math.Min(regionWidth, FontSize(element, DefaultFontSize) * 6);
        offset = Math.Min(offset, regionWidth - minWidth);

        // Citação mantém o recuo da direita; tabela mantém a largura (o texto quebra nas células). Nunca menos que 6em.
        double width = element.Type is ElementType.Quote or ElementType.Table
            ? Math.Max(Math.Min(box.Width, regionWidth - offset), minWidth)
            : regionWidth - offset;

        var positioned = container.PaddingLeft((float)offset).Width((float)width);
        Render(Style(positioned, element), element, context);
    }
}
