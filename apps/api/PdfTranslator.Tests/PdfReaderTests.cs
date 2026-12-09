using System.ComponentModel;
using System.Diagnostics;
using PdfTranslator.Domain.Documents;
using PdfTranslator.Infrastructure.Pdf;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static PdfTranslator.Infrastructure.Pdf.PdfReader;

namespace PdfTranslator.Tests;

// Regras de leitura do PDF (antes eram Debug.Assert executados na inicialização da API).
public class PdfReaderTests
{
    // PNG de 1x1 pixel.
    static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    // Página de 800pt, corpo 10pt entre x=50 e x=450, títulos de 20/16/13pt.
    static readonly BodyStats BookStats = new(10, [50, 50], [450, 450], [20, 16, 13]);

    public PdfReaderTests() => QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    static PdfLine Line(double left, double right, double size, string text, string boldTerm = "", bool allBold = false, double top = 500) =>
        new(top, top - size, left, right, size, text, boldTerm, allBold);

    /// <summary>Linha com palavras estilizadas; BoldTerm = texto inteiro quando a linha é toda em negrito.</summary>
    static PdfLine StyledLine(double left, double right, double size, string text, bool allBold, double top, List<StyledWord>? words = null) =>
        new(top, top - size, left, right, size, text, allBold ? text : "", allBold, Words: words);

    static List<StyledWord> Words(params (string Text, bool Bold)[] words) =>
        words.Select(word => new StyledWord(word.Text, word.Bold, false, null)).ToList();

    /// <summary>Classifica as linhas como um bloco da página 0, com uma imagem entre y=200 e y=300.</summary>
    static Element ClassifyLines(params PdfLine[] lines) =>
        Classify(new PdfBlock(0, 800, [.. lines]), BookStats, [(300, 200)]);

    [Fact]
    public void Batch_joins_same_type_and_alignment_without_changing_input()
    {
        var items = new List<Element>
        {
            new(ElementType.Heading1, "T", null, 0),
            new(ElementType.Heading1, "U", null, 0),
            new(ElementType.Paragraph, "aaa", null, 0),
            new(ElementType.Paragraph, "bbb", null, 0),
            new(ElementType.Paragraph, new string('c', 10), null, 0),
            new(ElementType.Image, "", [1], 1),
            new(ElementType.Paragraph, "d", null, 0),
            new(ElementType.ListItem, "• a", null, 0, Alignment.Left),
            new(ElementType.ListItem, "• b", null, 0, Alignment.Left),
            new(ElementType.Paragraph, "e", null, 0, Alignment.Center),
        };

        var batches = Batch(items, 10);

        Assert.Equal(7, batches.Count);
        Assert.Equal("T U", batches[0].Text);
        Assert.Equal("aaa\n\nbbb", batches[1].Text);
        Assert.Equal(10, batches[2].Text.Length);
        Assert.Equal(ElementType.Image, batches[3].Type);
        Assert.True(batches[5].Text == "• a\n• b" && batches[6].Text == "e" && batches[6].Alignment == Alignment.Center,
            "Batch separa por tipo e alinhamento");
        Assert.True(items[0].Text == "T" && items[2].Text == "aaa", "Batch não deve alterar a entrada");

        Assert.Equal("exemplo de texto", JoinLines(["exem-", "plo", "de texto"]));
    }

    [Fact]
    public void Classify_detects_each_element_type()
    {
        Assert.Equal(ElementType.Footnote, ClassifyLines(Line(50, 450, 8, "1 Ver capítulo 2.", top: 100)).Type);

        Assert.Equal(ElementType.Caption, ClassifyLines(Line(50, 450, 10, "Figura 3 – Um gráfico")).Type);
        Assert.Equal(ElementType.Caption, ClassifyLines(Line(50, 450, 10, "Figure 2-1. Containers")).Type);
        Assert.Equal(ElementType.Paragraph, ClassifyLines(
            Line(50, 450, 10, "Figure 2-3 shows a comparison"),
            Line(50, 450, 10, "between VMs.")).Type);
        Assert.True(ClassifyLines(Line(120, 380, 9, "Um mapa antigo", top: 190)).Type == ElementType.Caption,
            "texto pequeno logo abaixo da imagem");

        Assert.True(ClassifyLines(Line(150, 350, 20, "Capítulo Um")) is { Type: ElementType.Heading1, Alignment: Alignment.Center });
        Assert.True(ClassifyLines(Line(50, 300, 16, "Seção")) is { Type: ElementType.Heading2, Alignment: Alignment.Left });
        Assert.Equal(ElementType.Heading3, ClassifyLines(Line(50, 300, 14, "Sub")).Type);
        Assert.Equal(ElementType.Heading3, ClassifyLines(Line(50, 200, 10, "Introdução", "Introdução", allBold: true)).Type);

        Assert.Equal(ElementType.ListItem, ClassifyLines(Line(50, 450, 10, "• primeiro item")).Type);
        Assert.Equal(ElementType.Paragraph, ClassifyLines(Line(50, 450, 10, "— Sim, disse ele.")).Type);

        Assert.True(ClassifyLines(Line(50, 450, 10, "Algoritmo — passos finitos", "Algoritmo"))
            is { Type: ElementType.GlossaryEntry, Text: "Algoritmo: passos finitos" });

        Assert.Equal(ElementType.Quote, ClassifyLines(
            Line(80, 420, 10, "uma citação longa"),
            Line(80, 420, 10, "que continua")).Type);

        Assert.True(ClassifyLines(
                Line(70, 250, 10, "Primeiro item"),
                Line(70, 200, 10, "Segundo item que"),
                Line(70, 150, 10, "quebra"))
            is { Type: ElementType.ListItem, Text: "Primeiro item\nSegundo item que quebra" });

        Assert.True(ClassifyLines(
                new PdfLine(500, 491, 50, 200, 9, "if (x)", "", false, Mono: true),
                new PdfLine(490, 481, 60, 200, 9, "y();", "", false, Mono: true))
            is { Type: ElementType.Code, Text: "if (x)\n  y();" });

        Assert.True(ClassifyLines(Line(150, 350, 10, "Para minha mãe")) is { Type: ElementType.Paragraph, Alignment: Alignment.Center });
        Assert.True(ClassifyLines(Line(300, 450, 10, "Fulano, 1999")) is { Type: ElementType.Paragraph, Alignment: Alignment.Right });
        Assert.True(ClassifyLines(Line(50, 450, 10, "texto"), Line(50, 450, 10, "normal."))
            is { Type: ElementType.Paragraph, Alignment: Alignment.Justify });

        // Livro alinhado à esquerda (direita irregular): parágrafo sai Left, não Justify.
        var leftAlignedBook = BookStats with { Justified = false };
        var paragraph = Classify(new PdfBlock(0, 800, [Line(50, 450, 10, "texto"), Line(50, 450, 10, "normal.")]), leftAlignedBook, []);
        Assert.Equal(Alignment.Left, paragraph.Alignment);
    }

    [Fact]
    public void Block_measures_ragged_margin_and_line_spacing()
    {
        var ragged = new PdfBlock(0, 800,
        [
            Line(50, 450, 10, "a", top: 500),
            Line(50, 400, 10, "b", top: 488),
            Line(50, 300, 10, "c", top: 476),
        ]);

        Assert.False(ragged.FlushRight);
        Assert.Equal(1.2, ragged.LineFactor, 3); // 12pt entre linhas com fonte de 10pt
    }

    [Fact]
    public void Reading_order_follows_rows_and_columns()
    {
        string Read(params (Box Box, string Text)[] items) => string.Concat(ReadingOrder(items));

        // Topos diferentes na mesma linha (ascendentes em fonte grande) continuam na mesma linha.
        Assert.Equal("forappsx", Read(
            (new Box(98, 60, 200, 240), "apps"),
            (new Box(100, 70, 100, 180), "for"),
            (new Box(50, 20, 0, 300), "x")));

        // Colunas desalinhadas: a da esquerda inteira antes da da direita, mesmo com o 1º parágrafo das duas na mesma altura.
        Assert.Equal("HABCR", Read(
            (new Box(760, 735, 50, 545), "H"),
            (new Box(700, 650, 50, 280), "A"),
            (new Box(700, 450, 310, 540), "R"),
            (new Box(640, 600, 50, 280), "B"),
            (new Box(590, 500, 50, 280), "C")));

        // Sumário: título e número de página na mesma linha continuam juntos (a "coluna" dos números é estreita demais).
        Assert.Equal("a1b2", Read(
            (new Box(700, 690, 50, 400), "a"),
            (new Box(700, 690, 520, 540), "1"),
            (new Box(680, 670, 50, 400), "b"),
            (new Box(680, 670, 520, 540), "2")));
    }

    [Fact]
    public void SplitBlock_breaks_on_indent_bullet_and_formula()
    {
        var blocks = SplitBlock(
        [
            Line(62, 450, 10, "a"),
            Line(50, 450, 10, "b"),
            Line(50, 300, 10, "c."),
            Line(62, 450, 10, "d"),
            Line(50, 450, 10, "e"),
        ], 10).ToList();
        Assert.True(blocks.Count == 2 && blocks[1][0].Text == "d", "recuo de 1ª linha abre parágrafo");

        blocks = SplitBlock([Line(50, 450, 10, "• a"), Line(62, 450, 10, "cont"), Line(50, 450, 10, "• b")], 10).ToList();
        Assert.True(blocks.Count == 2 && blocks[0].Count == 2, "continuação de item não quebra; marcador quebra");

        blocks = SplitBlock(
        [
            Line(50, 450, 10, "texto"),
            Line(50, 450, 10, "x = 2y") with { Math = true },
            Line(50, 450, 10, "mais texto"),
        ], 10).ToList();
        Assert.True(blocks.Count == 3 && blocks[1][0].Math, "fórmula não se mistura com texto");
    }

    [Fact]
    public void Paragraphs_of_a_batch_keep_the_original_spacing()
    {
        // Dois parágrafos de uma linha, 10pt. Como no PdfPig, a caixa vai da linha de base ao topo das maiúsculas (~7pt):
        // vão de 9pt entre as caixas = linhas de base a 16pt. Juntos num lote, saem a 16pt, não com uma linha vazia (~24pt).
        Element Paragraph(string text, double top) => new(ElementType.Paragraph, text, Alignment: Alignment.Left,
            Box: new(top, top - 7, 50, 545), FontSize: 10, LineHeight: 1.2);

        var batch = Batch([Paragraph("primeiro", 700), Paragraph("segundo", 684)], 1500).Single();
        Assert.Equal(9, batch.ParagraphGap, 3);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([new DocumentPage(595, 842, 50, 545, [batch])]));
        var words = pdf.GetPage(1).GetWords().ToList();

        double BaselineOf(string text) => words.First(word => word.Text == text).Letters[0].StartBaseLine.Y;

        Assert.InRange(BaselineOf("primeiro") - BaselineOf("segundo"), 15, 17);
    }

    /// <summary>Gera uma página A4 com o QuestPDF e lê de volta com o PdfReader.</summary>
    static DocumentPage ReadGenerated(Action<ColumnDescriptor> content, float margin = 50)
    {
        var bytes = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(margin);
            page.Content().Column(content);
        })).GeneratePdf();

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(path, bytes);
        try
        {
            return new PdfReader().Read(path).Pages[0];
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(path + ".ocr"))
            {
                Directory.Delete(path + ".ocr", recursive: true);
            }
        }
    }

    [Fact]
    public void Image_only_cover_of_a_text_book_stays_an_image()
    {
        // Capa só de imagem + 2 páginas de texto: não é livro escaneado, a capa continua imagem (sem OCR).
        var bytes = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Content().Image(TinyPng);
            });

            for (int textPage = 0; textPage < 2; textPage++)
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(50);
                    page.Content().Text("Plain text page with enough letters to count as a text layer.");
                });
            }
        }).GeneratePdf();

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(path, bytes);
        try
        {
            var cover = new PdfReader().Read(path).Pages[0];
            Assert.Contains(cover.Elements, element => element.Type == ElementType.Image);
        }
        finally
        {
            File.Delete(path);
        }

        Assert.False(Directory.Exists(path + ".ocr"));
    }

    [Fact]
    public void Scanned_page_goes_through_ocr()
    {
        // Só verifica onde há tesseract (no Docker); no Windows sem ele, sai sem verificar.
        if (!IsTesseractInstalled())
        {
            return;
        }

        var textPdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(60);
            page.Content().Text(string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 6))).FontSize(14);
        })).GeneratePdf();

        // "Escaneia" a página: vira só uma imagem.
        var scannedImage = Snapshot(textPdf, 0, 841.89, new Box(841.89, 0, 0, 595.28), 200);
        var page = ReadGenerated(column => column.Item().Image(scannedImage), margin: 0);

        Assert.Contains("quick brown fox", string.Join(" ", page.Elements.Select(element => element.Text)));
        Assert.DoesNotContain(page.Elements, element => element.Type == ElementType.Image);
    }

    static bool IsTesseractInstalled()
    {
        try
        {
            var startInfo = new ProcessStartInfo("tesseract", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = Process.Start(startInfo)!;
            process.WaitForExit();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public void Ocr_tsv_becomes_blocks_of_lines()
    {
        // 300 dpi: 1 px = 0,24 pt; y do Tesseract conta de cima, o do PdfPig de baixo.
        var tsv = "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n"
            + "1\t1\t0\t0\t0\t0\t0\t0\t2480\t3508\t-1\t\n"
            + "5\t1\t1\t1\t1\t1\t300\t300\t200\t40\t96.5\tHello\n"
            + "5\t1\t1\t1\t1\t2\t520\t300\t220\t40\t95.1\tworld.\r\n"
            + "5\t1\t1\t1\t2\t1\t300\t360\t150\t40\t93\tSecond\n"
            + "5\t1\t1\t1\t2\t2\t460\t360\t20\t40\t-1\t \n"
            + "5\t1\t2\t1\t1\t1\t300\t600\t500\t80\t90\tTitle\n";

        var blocks = ParseTsv(tsv, 842, 300);

        Assert.Equal(2, blocks.Count);
        Assert.Equal(["Hello world.", "Second"], blocks[0].Select(line => line.Text));

        var firstLine = blocks[0][0];
        var firstLineRounded = firstLine with
        {
            Top = Math.Round(firstLine.Top, 1),
            Bottom = Math.Round(firstLine.Bottom, 1),
            Right = Math.Round(firstLine.Right, 1),
        };
        Assert.Equal(new PdfLine(770, 760.4, 72, 177.6, 9.5, "Hello world.", "", false), firstLineRounded);
        Assert.Equal(19, blocks[1][0].Size);
    }

    [Fact]
    public void Table_with_borders_round_trip()
    {
        // Tabela com bordas: o leitor acha a grade e as células, e o escritor desenha de novo.
        string[] cells = ["Name", "Value", "Alpha", "First – letter", "Beta", "Second letter"];
        var table = ReadGenerated(column =>
        {
            column.Item().PaddingBottom(20).Text("Some introduction text before the table.");
            column.Item().Table(tableDescriptor =>
            {
                tableDescriptor.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn(2);
                });

                foreach (var cellText in cells)
                {
                    tableDescriptor.Cell().Border(1).Padding(3).Text(cellText);
                }
            });
        }).Elements.Single(element => element.Type == ElementType.Table);

        Assert.Equal(string.Join("\n", cells), table.Text);
        Assert.InRange(table.Columns![1] / table.Columns[0], 1.8, 2.2);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([new DocumentPage(595, 842, 50, 545, [table])]));
        Assert.Contains(pdf.GetPage(1).GetWords(), word => word.Text == "Second");
    }

    [Fact]
    public void Vector_diagram_becomes_snapshot()
    {
        // 12 formas encostadas umas nas outras (um "fluxograma"): vira uma imagem recortada do original, e o texto em volta não.
        var shapes = string.Concat(Enumerable.Range(0, 12).Select(index =>
        {
            int shapeLeft = index % 4 * 50;
            int shapeTop = index / 4 * 50;
            return $"<rect x='{shapeLeft}' y='{shapeTop}' width='52' height='52' fill='none' stroke='black'/>"
                + $"<circle cx='{shapeLeft + 26}' cy='{shapeTop + 26}' r='10'/>";
        }));

        var page = ReadGenerated(column =>
        {
            column.Item().PaddingBottom(20).Text("Text above the diagram.");
            column.Item().Width(210).Height(160).Svg($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 210 160'>{shapes}</svg>");
            column.Item().PaddingTop(20).Text("Text below the diagram.");
        });

        var diagram = page.Elements.Single(element => element.Type == ElementType.Image);
        Assert.InRange(diagram.Box!.Width, 190, 220);
        Assert.InRange(diagram.Box.Height, 140, 170);
        Assert.Equal(2, page.Elements.Count(element => element.IsTranslatable));
        QuestPDF.Infrastructure.Image.FromBinaryData(diagram.Image!); // PNG válido
    }

    static Element Paragraph(string text, double top, double left, double right) =>
        new(ElementType.Paragraph, text, Box: new(top, top - 20, left, right), FontSize: 10);

    static string Grow(string word) => string.Concat(Enumerable.Repeat(word + " ", 12));

    [Fact]
    public void Writer_keeps_columns_images_and_notes_in_place()
    {
        // Colunas lado a lado não se juntam; blocos da mesma coluna se juntam com a caixa unida.
        var batches = Batch([Paragraph("a", 700, 50, 280), Paragraph("b", 700, 310, 540), Paragraph("c", 670, 310, 540)], 1500);
        Assert.Equal(2, batches.Count);
        Assert.Equal("b\n\nc", batches[1].Text);
        Assert.Equal(new Box(700, 650, 310, 540), batches[1].Box);

        // Página com duas colunas, imagem e nota: 1 página do tamanho original, cada bloco no seu lugar.
        var page = new DocumentPage(595, 842, 50, 545,
        [
            new(ElementType.Heading1, "Capítulo", null, 0, Alignment.Center, new(760, 735, 200, 395), 22),
            Paragraph(Grow("esquerda"), 700, 50, 280),
            Paragraph(Grow("direita"), 700, 310, 540),
            new(ElementType.Image, "", TinyPng, 200, Box: new(600, 400, 150, 350)),
            new(ElementType.Caption, "Figura 1. Teste", null, 0, Alignment.Center, new(395, 385, 230, 320), 9),
            new(ElementType.Footnote, "1 Uma nota.", null, 0, Alignment.Justify, new(60, 50, 50, 300), 8),
        ]);
        Assert.Equal((1f, PdfWriter.Layout.Positioned), PdfWriter.Fit(page));

        // Texto que já ocupava a página inteira e cresceu na tradução: a página encolhe (até 80%) em vez de transbordar.
        var fullPageText = Paragraph(string.Concat(Enumerable.Repeat("palavra ", 1100)), 800, 50, 545) with { Box = new(800, 60, 50, 545) };
        var fullPage = new DocumentPage(595, 842, 50, 545, [fullPageText]);
        Assert.InRange(PdfWriter.Fit(fullPage).Scale, .8f, .95f);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([page]));
        Assert.Equal(1, pdf.NumberOfPages);
        Assert.Equal(595, pdf.GetPage(1).Width, 0);

        var words = pdf.GetPage(1).GetWords().ToList();
        Assert.True(words.First(word => word.Text == "direita").BoundingBox.Left > 300, "coluna da direita fica à direita");
        Assert.True(words.First(word => word.Text == "nota.").BoundingBox.Bottom < 100, "nota de rodapé embaixo");
    }

    [Fact]
    public void Writer_keeps_misaligned_columns_at_original_height()
    {
        // O 2º parágrafo da esquerda fica na altura original, não abaixo do bloco longo da direita.
        var page = new DocumentPage(595, 842, 50, 545,
        [
            Paragraph("um", 700, 50, 280) with { Box = new(700, 650, 50, 280) },
            Paragraph(Grow("longo"), 700, 310, 540) with { Box = new(700, 450, 310, 540) },
            Paragraph("dois", 640, 50, 280) with { Box = new(640, 600, 50, 280) },
        ]);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([page]));
        var secondParagraph = pdf.GetPage(1).GetWords().First(word => word.Text == "dois").BoundingBox;

        Assert.True(secondParagraph.Left < 300 && secondParagraph.Top > 560,
            $"'dois' na coluna da esquerda, perto da altura original (topo {secondParagraph.Top})");
    }

    [Fact]
    public void Writer_uses_serif_and_mono_only_when_available()
    {
        var available = new HashSet<string>(["Lato", "Times New Roman", "Consolas"], StringComparer.OrdinalIgnoreCase);

        Assert.Equal("Times New Roman", PdfWriter.Family(new(ElementType.Paragraph, "x", Serif: true), available));
        Assert.Equal("Consolas", PdfWriter.Family(new(ElementType.Code, "x"), available));
        Assert.Null(PdfWriter.Family(new(ElementType.Paragraph, "x"), available));
        Assert.Null(PdfWriter.Family(new(ElementType.Paragraph, "x", Serif: true), new HashSet<string>(["Lato"])));
    }

    [Fact]
    public void Bold_subheadings_split_from_paragraphs_and_multiline_heading_stays_bold()
    {
        var stats = new BodyStats(10, [50, 50], [450, 450], [20, 16]);
        Element ClassifyBlock(List<PdfLine> lines) => Classify(new PdfBlock(0, 800, lines), stats, []);

        // Subtítulo AllBold colado no parágrafo abaixo: SplitBlock separa.
        var blocks = SplitBlock(
        [
            StyledLine(50, 220, 11, "Join the community", true, 500,
                Words(("Join", true), ("the", true), ("community", true))),
            StyledLine(50, 450, 10, "We created a Discord group.", false, 486,
                Words(("We", false), ("created", false), ("a", false), ("Discord", false), ("group.", false))),
        ], 10).ToList();
        Assert.Equal(2, blocks.Count);
        Assert.Equal(ElementType.Heading3, ClassifyBlock(blocks[0]).Type);
        Assert.Equal(ElementType.Paragraph, ClassifyBlock(blocks[1]).Type);

        // Subtítulo AllBold com 2 linhas (como "Step 1 - Understand the Problem and Establish Design / Scope"): vira Heading3.
        var twoLineHeading = ClassifyBlock(
        [
            StyledLine(50, 440, 11, "Step 1 - Understand the Problem and Establish Design", true, 500),
            StyledLine(50, 110, 11, "Scope", true, 485),
        ]);
        Assert.Equal(ElementType.Heading3, twoLineHeading.Type);

        // Negrito inline atravessando quebra de linha NÃO divide o bloco e vira **...** contínuo.
        var inlineBoldLines = new List<PdfLine>
        {
            StyledLine(50, 450, 10, "Round it up. 10 is used", false, 500,
                Words(("Round", false), ("it", false), ("up.", false), ("10", true), ("is", true), ("used", true))),
            StyledLine(50, 450, 10, "throughout this book daily.", false, 486,
                Words(("throughout", true), ("this", true), ("book", true), ("daily.", false))),
        };
        Assert.Single(SplitBlock(inlineBoldLines, 10).ToList());

        var paragraph = ClassifyBlock(inlineBoldLines);
        Assert.True(paragraph.HasMarkup);
        Assert.Equal("Round it up. **10 is used throughout this book** daily.", paragraph.Text);

        // Continuação em negrito iniciando com minúscula não deve virar GlossaryEntry com ": ".
        var lowercaseBold = ClassifyBlock(
        [
            StyledLine(50, 450, 10, "throughout this book to represent seconds.", false, 480,
                Words(("throughout", true), ("this", true), ("book", true), ("to", false), ("represent", false), ("seconds.", false))),
        ]);
        Assert.Equal(ElementType.Paragraph, lowercaseBold.Type);
        Assert.Equal("**throughout this book** to represent seconds.", lowercaseBold.Text);
    }

    [Fact]
    public void Vector_bullet_list_with_wrapped_lines_stays_list_item_not_quote()
    {
        var stats = new BodyStats(10, [50, 50], [450, 450], [20]);
        var lines = new List<PdfLine>
        {
            new(500, 490, 90, 420, 10, "Data privacy. Location info is sensitive data.", "", false, HasBullet: true),
            new(486, 476, 90, 420, 10, "We need to comply with GDPR and CCPA regulations.", "", false, HasBullet: false),
            new(472, 462, 90, 420, 10, "High availability. Handle spikes in traffic.", "", false, HasBullet: true),
        };

        var blocks = SplitBlock(lines, 10).ToList();

        Assert.Equal(2, blocks.Count);
        Assert.Equal(ElementType.ListItem, Classify(new PdfBlock(0, 800, blocks[0]), stats, []).Type);
        Assert.Equal(ElementType.ListItem, Classify(new PdfBlock(0, 800, blocks[1]), stats, []).Type);
    }

    [Fact]
    public void Distinct_links_are_not_merged_in_split_or_batch()
    {
        var forewordLink = new ElementLink(TargetPage: 8, Color: "#0000ED", Underline: true);
        var chapterLink = new ElementLink(TargetPage: 13, Color: "#0000ED", Underline: true);

        var blocks = SplitBlock(
        [
            new(700, 688, 70, 200, 12, "FOREWORD", "", false, LineLink: forewordLink),
            new(684, 672, 70, 300, 12, "Chapter 1. Proximity Service", "", false, LineLink: chapterLink),
        ], 12).ToList();
        Assert.Equal(2, blocks.Count);

        var batches = Batch(
        [
            new(ElementType.Paragraph, "FOREWORD", Alignment: Alignment.Left, Box: new(700, 688, 70, 200), Link: forewordLink),
            new(ElementType.Paragraph, "Chapter 1", Alignment: Alignment.Left, Box: new(684, 672, 70, 300), Link: chapterLink),
        ], 1500);
        Assert.Equal(2, batches.Count);
    }

    [Fact]
    public void Page_number_detection_matches_original_presence()
    {
        // PDF sem números de página -> HasPageNumber == false em todas.
        var withoutNumbersPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(withoutNumbersPath, Document.Create(document =>
        {
            foreach (var chapter in Enumerable.Range(1, 4))
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(50);
                    page.Content().Text($"Chapter {chapter} content without pagination.");
                });
            }
        }).GeneratePdf());

        // PDF com capa só de imagem + 4 páginas numeradas -> capa false, páginas 2..5 true.
        var withNumbersPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(withNumbersPath, Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Content().Image(TinyPng);
            });

            foreach (var pageNumber in Enumerable.Range(2, 4))
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(50);
                    page.Content().Text($"Body text on page {pageNumber} with enough words.");
                    page.Footer().AlignCenter().Text($"{pageNumber}");
                });
            }
        }).GeneratePdf());

        try
        {
            var withoutNumbers = new PdfReader().Read(withoutNumbersPath);
            Assert.All(withoutNumbers.Pages, page => Assert.False(page.HasPageNumber));

            var withNumbers = new PdfReader().Read(withNumbersPath);
            Assert.False(withNumbers.Pages[0].HasPageNumber);
            Assert.All(withNumbers.Pages.Skip(1), page => Assert.True(page.HasPageNumber));
        }
        finally
        {
            File.Delete(withoutNumbersPath);
            File.Delete(withNumbersPath);
        }
    }
}
