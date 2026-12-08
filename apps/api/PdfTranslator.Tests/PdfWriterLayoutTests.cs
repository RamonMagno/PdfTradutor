using PdfTranslator.Domain.Documents;
using PdfTranslator.Infrastructure.Pdf;

namespace PdfTranslator.Tests;

// Páginas que o QuestPDF não consegue montar ("conflicting size constraints"): um elemento que não cabe em página nenhuma
// derruba a geração do livro inteiro. Cada caso reproduz uma causa possível; o PdfWriter deve gerar o PDF mesmo assim.
public class PdfWriterLayoutTests
{
    public PdfWriterLayoutTests() => QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    static string Words(string w, int n) => string.Concat(Enumerable.Repeat(w + " ", n));
    static Element P(string t, Box b, double size = 10) => new(ElementType.Paragraph, t, Box: b, FontSize: size);
    static DocumentPage Page(params Element[] es) => new(595, 842, 50, 545, [.. es]);

    static void AssertWrites(DocumentPage page, PdfWriter.Layout? layout = null)
    {
        if (layout != null) Assert.Equal(layout, PdfWriter.Fit(page).Layout);
        var bytes = new PdfWriter().Write([page]);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.True(pdf.NumberOfPages >= 1);
    }

    [Fact] // Causa 1: notas traduzidas mais altas que a página; o Footer não continua na página seguinte.
    public void FooterTallerThanPage() => AssertWrites(Page(
        P("Corpo.", new(700, 690, 50, 545)),
        new(ElementType.Footnote, "1 " + Words("nota", 3000), Box: new(120, 40, 50, 545), FontSize: 8)), PdfWriter.Layout.NotesInBody);

    [Fact] // Causa 1b: bloco em fonte menor começando com número no meio da página (rótulo de diagrama, lista) vira nota.
    public void SmallNumberedBlockClassifiedAsFootnote() => AssertWrites(Page(
        Enumerable.Range(1, 40).Select(i => new Element(ElementType.Footnote, $"{i} " + Words("passo", 60),
            Box: new(800 - i * 18, 790 - i * 18, 50, 545), FontSize: 8)).ToArray()));

    [Fact] // Causa 2: o vão original acima do bloco (PaddingTop) mais a 1ª linha não cabem na área que o rodapé deixa.
    public void GapAboveBlockLargerThanAreaLeftByFooter() => AssertWrites(Page(
        P("Último parágrafo antes das notas.", new(150, 130, 50, 545)),
        new(ElementType.Footnote, "1 " + Words("nota", 400), Box: new(120, 40, 50, 545), FontSize: 8)), PdfWriter.Layout.NotesInBody);

    [Fact] // Causa 2b: texto que transborda leva o mesmo PaddingTop para a página extra.
    public void OverflowKeepsLargeGapOnExtraPage() => AssertWrites(Page(
        P("Topo.", new(800, 790, 50, 545)),
        P(Words("traduzido", 2500), new(100, 60, 50, 545)),
        new(ElementType.Footnote, "1 " + Words("nota", 150), Box: new(50, 40, 50, 545), FontSize: 8)));

    [Fact] // Causa 3: item de lista numa coluna estreita; o marcador é um ConstantItem de 2em (~22pt).
    public void ListItemInNarrowColumn() => AssertWrites(Page(
        P(Words("texto", 20), new(700, 690, 50, 500)),
        new(ElementType.ListItem, "• a", Alignment: Alignment.Left, Box: new(700, 690, 520, 530), FontSize: 11)), PdfWriter.Layout.Positioned);

    [Fact] // Causa 3b: tabela estreita; Padding(3) + borda por célula maior que a coluna.
    public void TableNarrowerThanCellPadding() => AssertWrites(Page(
        P(Words("texto", 20), new(700, 690, 50, 500)),
        new(ElementType.Table, "a\nb\nc", Box: new(700, 690, 520, 532), FontSize: 9, Columns: [4, 4, 4])), PdfWriter.Layout.Positioned);

    [Fact] // Causa 3c: código numa coluna estreita; Padding(4) dos dois lados.
    public void CodeInNarrowColumn() => AssertWrites(Page(
        P(Words("texto", 20), new(700, 690, 50, 500)),
        new(ElementType.Code, "x = 1", Box: new(700, 690, 520, 526), FontSize: 8.5)), PdfWriter.Layout.Positioned);

    [Fact] // Causa 3d: palavra numa coluna de poucos pontos (rótulo de diagrama ao lado do texto).
    public void WordInTinyColumn() => AssertWrites(Page(
        P(Words("texto", 20), new(700, 690, 50, 500)),
        P("Balanceador", new(700, 690, 520, 523))), PdfWriter.Layout.Positioned);

    [Fact] // Vão original + linha enorme maiores que a página em qualquer escala: só o layout simples (sem vãos) monta.
    public void GapPlusLineTallerThanPageFallsBackToSimpleLayout()
    {
        var page = Page(P("x", new(30, 0, 50, 545), size: 400));
        Assert.Equal(PdfWriter.Layout.Simple, PdfWriter.Fit(page).Layout);
        AssertWrites(page);
    }

    [Fact] // Nem o layout simples monta (coluna de tabela menor que o padding): mensagem em português com a página.
    public void UnbuildablePageReportsPageNumber()
    {
        var bad = Page(new Element(ElementType.Table, "a\nb", Box: new(700, 600, 50, 545), FontSize: 9, Columns: [1, 5000]));
        var ex = Assert.Throws<PdfTranslator.Domain.DomainException>(() => new PdfWriter().Write([Page(P("ok", new(700, 690, 50, 545))), bad]));
        Assert.Contains("página 2", ex.Message);
        Assert.Contains("Retomar", ex.Message);
    }

    [Fact] // Causa 4: uma linha de tabela mais alta que a página não se divide.
    public void TableRowTallerThanPage() => AssertWrites(Page(
        new Element(ElementType.Table, "a\n" + Words("célula", 3000), Box: new(700, 600, 50, 545), FontSize: 9, Columns: [100, 400])));

    [Fact] // Capa full-bleed esticada (aspecto bruto diferente da caixa do PDF) e sem número de página no rodapé.
    public void FullBleedCoverPreservesBoxProportionsWithoutFooterPageNumber()
    {
        // PNG 1x2 (aspecto 0.5) desenhado numa caixa full-bleed 612x792 (aspecto 0.773): deve preencher 612x792 sem rodapé.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAACCAYAAACZgbYnAAAAEElEQVR42mP8z8BQz0AEYBxVSF+FABJADveWkH6oAAAAAElFTkSuQmCC");
        var cover = new DocumentPage(612, 792, 72, 540,
            [new Element(ElementType.Image, "", png, 612, Box: new(792, 0, 0, 612))],
            HasPageNumber: false);
        var bytes = new PdfWriter().Write(new DocumentContent([cover], []));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.Equal(1, pdf.NumberOfPages);
        var pg = pdf.GetPage(1);
        Assert.Empty(pg.GetWords()); // sem número "1" no rodapé
        var img = pg.GetImages().Single();
        Assert.InRange(img.BoundingBox.Width, 610, 612.5);
        Assert.InRange(img.BoundingBox.Height, 790, 792.5);
    }

    [Fact] // Rodapé condicional: só aparece número de página quando HasPageNumber é true.
    public void FooterPageNumberIsConditional()
    {
        var pNo = new DocumentPage(595, 842, 50, 545, [P("Texto sem numero.", new(700, 685, 50, 545))], HasPageNumber: false);
        var pYes = new DocumentPage(595, 842, 50, 545, [P("Texto com numero.", new(700, 685, 50, 545))], HasPageNumber: true);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write(new DocumentContent([pNo, pYes], [])));
        Assert.DoesNotContain(pdf.GetPage(1).GetWords(), w => w.Text == "1");
        Assert.Contains(pdf.GetPage(2).GetWords(), w => w.Text == "2" && w.BoundingBox.Bottom < 80);
    }

    [Fact] // Formatação inline (**negrito**, *itálico*) e proteção de asteriscos literais quando HasMarkup = false.
    public void InlineBoldItalicAndLiteralAsterisks()
    {
        var pRich = new Element(ElementType.Paragraph, "Normal **forte** e *enfase* fim.", Alignment: Alignment.Left,
            Box: new(700, 680, 50, 545), FontSize: 11, HasMarkup: true);
        var pLiteral = new Element(ElementType.Paragraph, "Expr **kwargs e 2 * 3.", Alignment: Alignment.Left,
            Box: new(650, 630, 50, 545), FontSize: 11, HasMarkup: false);
        var bytes = new PdfWriter().Write([Page(pRich, pLiteral)]);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var words = pdf.GetPage(1).GetWords().ToList();
        var forte = words.First(w => w.Text == "forte");
        var enfase = words.First(w => w.Text == "enfase");
        var normal = words.First(w => w.Text == "Normal");
        Assert.Contains("Bold", forte.Letters[0].FontName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Italic", enfase.Letters[0].FontName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bold", normal.Letters[0].FontName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(words, w => w.Text == "**kwargs");
    }

    [Fact] // Round-trip de links internos (com transbordo de página), links externos e bookmarks laterais (Outlines).
    public void InternalLinksExternalLinksAndBookmarksSurviveOverflow()
    {
        var tocLink = new ElementLink(TargetPage: 3, Color: "#0000ED", Underline: true);
        var extLink = new ElementLink(Uri: "https://example.org/docs", Color: "#0000ED", Underline: true);

        // Página 1: sumário apontando para página original 3 + link externo inline.
        var page1 = new DocumentPage(595, 842, 50, 545,
        [
            new(ElementType.Paragraph, "Capítulo 1", Alignment: Alignment.Left, Box: new(750, 735, 50, 300), FontSize: 12, Link: tocLink),
            new(ElementType.Paragraph, "Veja [a documentação](lnk:1) agora.", Alignment: Alignment.Left, Box: new(710, 695, 50, 400), FontSize: 11, HasMarkup: true, InlineLinks: [extLink]),
        ]);
        // Página 2: muito texto -> transborda para 2 páginas no PDF traduzido (páginas 2 e 3)!
        var page2 = new DocumentPage(595, 842, 50, 545,
        [
            P(Words("overflow", 2500), new(800, 60, 50, 545), size: 12),
        ]);
        // Página 3 original -> cai na página >= 4 no PDF traduzido!
        var page3 = new DocumentPage(595, 842, 50, 545,
        [
            new(ElementType.Heading1, "Capítulo 1", Alignment: Alignment.Left, Box: new(750, 725, 50, 350), FontSize: 18),
        ]);

        var bookmarks = new List<DocumentBookmark> { new("Capítulo 1", 3, []) };
        var bytes = new PdfWriter().Write(new DocumentContent([page1, page2, page3], bookmarks));

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.True(pdf.NumberOfPages >= 4, $"Esperado transbordo na pág. 2 (>=4 págs, veio {pdf.NumberOfPages})");

        // Bookmarks apontam para a página traduzida deslocada (última página).
        Assert.True(pdf.TryGetBookmarks(out var outBm));
        var node = Assert.IsType<UglyToad.PdfPig.Outline.DocumentBookmarkNode>(Assert.Single(outBm.Roots));
        Assert.Equal("Capítulo 1", node.Title);
        Assert.Equal(pdf.NumberOfPages, node.PageNumber);

        // Links internos e externos sobreviveram na página 1!
        var links = pdf.GetPage(1).GetAnnotations().Where(a => a.Type == UglyToad.PdfPig.Annotations.AnnotationType.Link).ToList();
        Assert.Contains(links, a => a.Action is UglyToad.PdfPig.Actions.UriAction u && u.Uri == "https://example.org/docs");
        Assert.Contains(links, a => a.Action is UglyToad.PdfPig.Actions.GoToAction g && g.Destination?.PageNumber == pdf.NumberOfPages);
    }
}
