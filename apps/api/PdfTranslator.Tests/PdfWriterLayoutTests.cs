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
}
