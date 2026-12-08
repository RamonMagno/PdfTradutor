using PdfTranslator.Domain.Documents;
using QuestPDF.Fluent;
using PdfTranslator.Infrastructure.Pdf;
using static PdfTranslator.Infrastructure.Pdf.PdfReader;

namespace PdfTranslator.Tests;

// Regras de leitura do PDF (antes eram Debug.Assert executados na inicialização da API).
public class PdfReaderTests
{
    [Fact]
    public void Rules()
    {
        var items = new List<Element>
        {
            new(ElementType.Heading1, "T", null, 0), new(ElementType.Heading1, "U", null, 0), new(ElementType.Paragraph, "aaa", null, 0), new(ElementType.Paragraph, "bbb", null, 0),
            new(ElementType.Paragraph, new string('c', 10), null, 0), new(ElementType.Image, "", [1], 1), new(ElementType.Paragraph, "d", null, 0),
            new(ElementType.ListItem, "• a", null, 0, Alignment.Left), new(ElementType.ListItem, "• b", null, 0, Alignment.Left), new(ElementType.Paragraph, "e", null, 0, Alignment.Center),
        };
        var b = Batch(items, 10);
        Assert.True(b.Count == 7 && b[0].Text == "T U" && b[1].Text == "aaa\n\nbbb" && b[2].Text.Length == 10 && b[3].Type == ElementType.Image);
        Assert.True(b[5].Text == "• a\n• b" && b[6].Text == "e" && b[6].Alignment == Alignment.Center, "Batch separa por tipo e alinhamento");
        Assert.True(items[0].Text == "T" && items[2].Text == "aaa", "Batch não deve alterar a entrada");
        Assert.True(JoinLines(["exem-", "plo", "de texto"]) == "exemplo de texto");

        // Página de 800pt, corpo 10pt entre x=50 e x=450, títulos de 20/16/13pt.
        var st = new Stats(10, [50, 50], [450, 450], [20, 16, 13]);
        static Ln L(double left, double right, double size, string text, string term = "", bool allBold = false, double top = 500) =>
            new(top, top - size, left, right, size, text, term, allBold);
        Element C(params Ln[] ls) => Classify(new Feat(0, 800, [.. ls]), st, [(300, 200)]);
        Assert.True(C(L(50, 450, 8, "1 Ver capítulo 2.", top: 100)).Type == ElementType.Footnote);
        Assert.True(C(L(50, 450, 10, "Figura 3 – Um gráfico")).Type == ElementType.Caption && C(L(50, 450, 10, "Figure 2-1. Containers")).Type == ElementType.Caption);
        Assert.True(C(L(50, 450, 10, "Figure 2-3 shows a comparison"), L(50, 450, 10, "between VMs.")).Type == ElementType.Paragraph);
        Assert.True(C(L(120, 380, 9, "Um mapa antigo", top: 190)).Type == ElementType.Caption, "texto pequeno logo abaixo da imagem");
        Assert.True(C(L(150, 350, 20, "Capítulo Um")) is { Type: ElementType.Heading1, Alignment: Alignment.Center });
        Assert.True(C(L(50, 300, 16, "Seção")) is { Type: ElementType.Heading2, Alignment: Alignment.Left });
        Assert.True(C(L(50, 300, 14, "Sub")).Type == ElementType.Heading3 && C(L(50, 200, 10, "Introdução", "Introdução", true)).Type == ElementType.Heading3);
        Assert.True(C(L(50, 450, 10, "• primeiro item")).Type == ElementType.ListItem && C(L(50, 450, 10, "— Sim, disse ele.")).Type == ElementType.Paragraph);
        Assert.True(C(L(50, 450, 10, "Algoritmo — passos finitos", "Algoritmo")) is { Type: ElementType.GlossaryEntry, Text: "Algoritmo: passos finitos" });
        Assert.True(C(L(80, 420, 10, "uma citação longa"), L(80, 420, 10, "que continua")).Type == ElementType.Quote);
        Assert.True(C(L(70, 250, 10, "Primeiro item"), L(70, 200, 10, "Segundo item que"), L(70, 150, 10, "quebra")) is { Type: ElementType.ListItem, Text: "Primeiro item\nSegundo item que quebra" });
        Assert.True(C(new Ln(500, 491, 50, 200, 9, "if (x)", "", false, true), new Ln(490, 481, 60, 200, 9, "y();", "", false, true)) is { Type: ElementType.Code, Text: "if (x)\n  y();" });
        Assert.True(C(L(150, 350, 10, "Para minha mãe")) is { Type: ElementType.Paragraph, Alignment: Alignment.Center });
        Assert.True(C(L(300, 450, 10, "Fulano, 1999")) is { Type: ElementType.Paragraph, Alignment: Alignment.Right });
        Assert.True(C(L(50, 450, 10, "texto"), L(50, 450, 10, "normal.")) is { Type: ElementType.Paragraph, Alignment: Alignment.Justify });

        Assert.True(string.Concat(ReadingOrder([(new Box(98, 60, 200, 240), "apps"), (new Box(100, 70, 100, 180), "for"), (new Box(50, 20, 0, 300), "x")])) == "forappsx");
        // Colunas desalinhadas: a da esquerda inteira antes da da direita, mesmo com o 1º parágrafo das duas na mesma altura.
        Assert.Equal("HABCR", string.Concat(ReadingOrder([(new Box(760, 735, 50, 545), "H"), (new Box(700, 650, 50, 280), "A"), (new Box(700, 450, 310, 540), "R"),
            (new Box(640, 600, 50, 280), "B"), (new Box(590, 500, 50, 280), "C")])));
        // Sumário: título e número de página na mesma linha continuam juntos (a "coluna" dos números é estreita demais).
        Assert.Equal("a1b2", string.Concat(ReadingOrder([(new Box(700, 690, 50, 400), "a"), (new Box(700, 690, 520, 540), "1"), (new Box(680, 670, 50, 400), "b"), (new Box(680, 670, 520, 540), "2")])));

        var split = SplitBlock([L(62, 450, 10, "a"), L(50, 450, 10, "b"), L(50, 300, 10, "c."), L(62, 450, 10, "d"), L(50, 450, 10, "e")], 10).ToList();
        Assert.True(split.Count == 2 && split[1][0].Text == "d", "recuo de 1ª linha abre parágrafo");
        split = SplitBlock([L(50, 450, 10, "• a"), L(62, 450, 10, "cont"), L(50, 450, 10, "• b")], 10).ToList();
        Assert.True(split.Count == 2 && split[0].Count == 2, "continuação de item não quebra; marcador quebra");
        split = SplitBlock([L(50, 450, 10, "texto"), L(50, 450, 10, "x = 2y") with { Math = true }, L(50, 450, 10, "mais texto")], 10).ToList();
        Assert.True(split.Count == 3 && split[1][0].Math, "fórmula não se mistura com texto");

        // Livro alinhado à esquerda (direita irregular): parágrafo sai Left, não Justify.
        Assert.Equal(Alignment.Left, Classify(new Feat(0, 800, [L(50, 450, 10, "texto"), L(50, 450, 10, "normal.")]), st with { Justified = false }, []).Alignment);
        var ragged = new Feat(0, 800, [L(50, 450, 10, "a", top: 500), L(50, 400, 10, "b", top: 488), L(50, 300, 10, "c", top: 476)]);
        Assert.False(ragged.FlushRight);
        Assert.Equal(1.2, ragged.LineFactor, 3); // 12pt entre linhas com fonte de 10pt
    }

    [Fact]
    public void Paragraphs_of_a_batch_keep_the_original_spacing()
    {
        // Dois parágrafos de uma linha, 10pt. Como no PdfPig, a caixa vai da linha de base ao topo das maiúsculas (~7pt):
        // vão de 9pt entre as caixas = linhas de base a 16pt. Juntos num lote, saem a 16pt, não com uma linha vazia (~24pt).
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        Element P(string t, double top) => new(ElementType.Paragraph, t, Alignment: Alignment.Left, Box: new(top, top - 7, 50, 545), FontSize: 10, LineHeight: 1.2);
        var batch = Batch([P("primeiro", 700), P("segundo", 684)], 1500).Single();
        Assert.Equal(9, batch.ParagraphGap, 3);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([new DocumentPage(595, 842, 50, 545, [batch])]));
        var words = pdf.GetPage(1).GetWords().ToList();
        var step = words.First(w => w.Text == "primeiro").Letters[0].StartBaseLine.Y - words.First(w => w.Text == "segundo").Letters[0].StartBaseLine.Y;
        Assert.InRange(step, 15, 17);
    }

    // Gera uma página A4 com o QuestPDF e lê de volta com o PdfReader.
    static DocumentPage ReadGenerated(Action<ColumnDescriptor> content, float margin = 50)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var bytes = Document.Create(d => d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(margin); p.Content().Column(content); })).GeneratePdf();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(path, bytes);
        try { return new PdfReader().Read(path).Pages[0]; }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(path + ".ocr")) Directory.Delete(path + ".ocr", true);
        }
    }

    [Fact]
    public void Image_only_cover_of_a_text_book_stays_an_image()
    {
        // Capa só de imagem + 2 páginas de texto: não é livro escaneado, a capa continua imagem (sem OCR).
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        var bytes = Document.Create(d =>
        {
            d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Content().Image(png); });
            for (int k = 0; k < 2; k++) d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(50); p.Content().Text("Plain text page with enough letters to count as a text layer."); });
        }).GeneratePdf();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(path, bytes);
        try { Assert.Contains(new PdfReader().Read(path).Pages[0].Elements, e => e.Type == ElementType.Image); }
        finally { File.Delete(path); }
        Assert.False(Directory.Exists(path + ".ocr"));
    }

    [Fact]
    public void Scanned_page_goes_through_ocr()
    {
        // Só verifica onde há tesseract (no Docker); no Windows sem ele, sai sem verificar.
        try { using var v = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("tesseract", "--version") { RedirectStandardOutput = true, RedirectStandardError = true })!; v.WaitForExit(); }
        catch (System.ComponentModel.Win32Exception) { return; }

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var text = Document.Create(d => d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(60); p.Content().Text(string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 6))).FontSize(14); })).GeneratePdf();
        var scan = Snapshot(text, 0, 841.89, new Box(841.89, 0, 0, 595.28), 200); // "escaneia" a página: vira só uma imagem
        var page = ReadGenerated(c => c.Item().Image(scan), margin: 0);
        Assert.Contains("quick brown fox", string.Join(" ", page.Elements.Select(e => e.Text)));
        Assert.DoesNotContain(page.Elements, e => e.Type == ElementType.Image);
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
        Assert.Equal(["Hello world.", "Second"], blocks[0].Select(l => l.Text));
        Assert.Equal(new Ln(770, 760.4, 72, 177.6, 9.5, "Hello world.", "", false), blocks[0][0] with { Top = Math.Round(blocks[0][0].Top, 1), Bottom = Math.Round(blocks[0][0].Bottom, 1), Right = Math.Round(blocks[0][0].Right, 1) });
        Assert.Equal(19, blocks[1][0].Size);
    }

    [Fact]
    public void Table_with_borders_round_trip()
    {
        // Tabela com bordas: o leitor acha a grade e as células, e o escritor desenha de novo.
        string[] cells = ["Name", "Value", "Alpha", "First – letter", "Beta", "Second letter"];
        var table = ReadGenerated(c =>
        {
            c.Item().PaddingBottom(20).Text("Some introduction text before the table.");
            c.Item().Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(2); });
                foreach (var s in cells) t.Cell().Border(1).Padding(3).Text(s);
            });
        }).Elements.Single(e => e.Type == ElementType.Table);
        Assert.Equal(string.Join("\n", cells), table.Text);
        Assert.InRange(table.Columns![1] / table.Columns[0], 1.8, 2.2);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([new DocumentPage(595, 842, 50, 545, [table])]));
        Assert.Contains(pdf.GetPage(1).GetWords(), w => w.Text == "Second");
    }

    [Fact]
    public void Vector_diagram_becomes_snapshot()
    {
        // 12 formas encostadas umas nas outras (um "fluxograma"): vira uma imagem recortada do original, e o texto em volta não.
        var shapes = string.Concat(Enumerable.Range(0, 12).Select(k => $"<rect x='{k % 4 * 50}' y='{k / 4 * 50}' width='52' height='52' fill='none' stroke='black'/><circle cx='{k % 4 * 50 + 26}' cy='{k / 4 * 50 + 26}' r='10'/>"));
        var page = ReadGenerated(c =>
        {
            c.Item().PaddingBottom(20).Text("Text above the diagram.");
            c.Item().Width(210).Height(160).Svg($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 210 160'>{shapes}</svg>");
            c.Item().PaddingTop(20).Text("Text below the diagram.");
        });
        var img = page.Elements.Single(e => e.Type == ElementType.Image);
        Assert.InRange(img.Box!.Width, 190, 220);
        Assert.InRange(img.Box.Height, 140, 170);
        Assert.Equal(2, page.Elements.Count(e => e.IsTranslatable));
        QuestPDF.Infrastructure.Image.FromBinaryData(img.Image!); // PNG válido
    }

    [Fact]
    public void Layout()
    {
        // Colunas lado a lado não se juntam; blocos da mesma coluna se juntam com a caixa unida.
        Element P(string t, double top, double left, double right) => new(ElementType.Paragraph, t, Box: new(top, top - 20, left, right), FontSize: 10);
        var b = Batch([P("a", 700, 50, 280), P("b", 700, 310, 540), P("c", 670, 310, 540)], 1500);
        Assert.True(b.Count == 2 && b[1].Text == "b\n\nc" && b[1].Box == new Box(700, 650, 310, 540));

        // Página com duas colunas, imagem e nota: 1 página do tamanho original, cada bloco no seu lugar.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        string Grow(string t) => string.Concat(Enumerable.Repeat(t + " ", 12));
        var page = new DocumentPage(595, 842, 50, 545,
        [
            new(ElementType.Heading1, "Capítulo", null, 0, Alignment.Center, new(760, 735, 200, 395), 22),
            P(Grow("esquerda"), 700, 50, 280), P(Grow("direita"), 700, 310, 540),
            new(ElementType.Image, "", png, 200, Box: new(600, 400, 150, 350)),
            new(ElementType.Caption, "Figura 1. Teste", null, 0, Alignment.Center, new(395, 385, 230, 320), 9),
            new(ElementType.Footnote, "1 Uma nota.", null, 0, Alignment.Justify, new(60, 50, 50, 300), 8),
        ]);
        Assert.Equal((1f, PdfWriter.Layout.Positioned), PdfWriter.Fit(page));
        // Texto que já ocupava a página inteira e cresceu na tradução: a página encolhe (até 80%) em vez de transbordar.
        var full = new DocumentPage(595, 842, 50, 545, [P(string.Concat(Enumerable.Repeat("palavra ", 1100)), 800, 50, 545) with { Box = new(800, 60, 50, 545) }]);
        Assert.InRange(PdfWriter.Fit(full).Scale, .8f, .95f);
        var bytes = new PdfWriter().Write([page]);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.Equal(1, pdf.NumberOfPages);
        Assert.Equal(595, pdf.GetPage(1).Width, 0);
        var words = pdf.GetPage(1).GetWords().ToList();
        Assert.True(words.First(w => w.Text == "direita").BoundingBox.Left > 300, "coluna da direita fica à direita");
        Assert.True(words.First(w => w.Text == "nota.").BoundingBox.Bottom < 100, "nota de rodapé embaixo");

        // Colunas desalinhadas: o 2º parágrafo da esquerda fica na altura original, não abaixo do bloco longo da direita.
        var cols = new DocumentPage(595, 842, 50, 545,
        [
            P("um", 700, 50, 280) with { Box = new(700, 650, 50, 280) },
            P(Grow("longo"), 700, 310, 540) with { Box = new(700, 450, 310, 540) },
            P("dois", 640, 50, 280) with { Box = new(640, 600, 50, 280) },
        ]);
        using var pdf2 = UglyToad.PdfPig.PdfDocument.Open(new PdfWriter().Write([cols]));
        var dois = pdf2.GetPage(1).GetWords().First(w => w.Text == "dois").BoundingBox;
        Assert.True(dois.Left < 300 && dois.Top > 560, $"'dois' na coluna da esquerda, perto da altura original (topo {dois.Top})");

        // Fonte: serifa e mono só se a família estiver disponível (senão a padrão).
        var avail = new HashSet<string>(["Lato", "Times New Roman", "Consolas"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Times New Roman", PdfWriter.Family(new(ElementType.Paragraph, "x", Serif: true), avail));
        Assert.Equal("Consolas", PdfWriter.Family(new(ElementType.Code, "x"), avail));
        Assert.Null(PdfWriter.Family(new(ElementType.Paragraph, "x"), avail));
        Assert.Null(PdfWriter.Family(new(ElementType.Paragraph, "x", Serif: true), new HashSet<string>(["Lato"])));
    }

    [Fact]
    public void Bold_subheadings_split_from_paragraphs_and_multiline_heading_stays_bold()
    {
        var st = new Stats(10, [50, 50], [450, 450], [20, 16]);
        static Ln L(double left, double right, double size, string text, bool allBold, double top, List<StyledWord>? words = null) =>
            new(top, top - size, left, right, size, text, allBold ? text : "", allBold, Words: words);

        // Subtítulo AllBold colado no parágrafo abaixo: SplitBlock separa.
        var split = SplitBlock([
            L(50, 220, 11, "Join the community", true, 500, [new("Join", true, false, null), new("the", true, false, null), new("community", true, false, null)]),
            L(50, 450, 10, "We created a Discord group.", false, 486, [new("We", false, false, null), new("created", false, false, null), new("a", false, false, null), new("Discord", false, false, null), new("group.", false, false, null)]),
        ], 10).ToList();
        Assert.Equal(2, split.Count);
        Assert.Equal(ElementType.Heading3, Classify(new Feat(0, 800, split[0]), st, []).Type);
        Assert.Equal(ElementType.Paragraph, Classify(new Feat(0, 800, split[1]), st, []).Type);

        // Subtítulo AllBold com 2 linhas (como "Step 1 - Understand the Problem and Establish Design / Scope"): vira Heading3.
        var twoLine = Classify(new Feat(0, 800, [
            L(50, 440, 11, "Step 1 - Understand the Problem and Establish Design", true, 500),
            L(50, 110, 11, "Scope", true, 485),
        ]), st, []);
        Assert.Equal(ElementType.Heading3, twoLine.Type);

        // Negrito inline atravessando quebra de linha NÃO divide o bloco e vira **...** contínuo.
        var inlineLines = new List<Ln>
        {
            L(50, 450, 10, "Round it up. 10 is used", false, 500, [new("Round", false, false, null), new("it", false, false, null), new("up.", false, false, null), new("10", true, false, null), new("is", true, false, null), new("used", true, false, null)]),
            L(50, 450, 10, "throughout this book daily.", false, 486, [new("throughout", true, false, null), new("this", true, false, null), new("book", true, false, null), new("daily.", false, false, null)]),
        };
        Assert.Single(SplitBlock(inlineLines, 10).ToList());
        var para = Classify(new Feat(0, 800, inlineLines), st, []);
        Assert.True(para.HasMarkup);
        Assert.Equal("Round it up. **10 is used throughout this book** daily.", para.Text);

        // Continuação em negrito iniciando com minúscula não deve virar GlossaryEntry com ": ".
        var lowerBold = Classify(new Feat(0, 800, [
            L(50, 450, 10, "throughout this book to represent seconds.", false, 480,
                [new("throughout", true, false, null), new("this", true, false, null), new("book", true, false, null), new("to", false, false, null), new("represent", false, false, null), new("seconds.", false, false, null)])
        ]), st, []);
        Assert.Equal(ElementType.Paragraph, lowerBold.Type);
        Assert.Equal("**throughout this book** to represent seconds.", lowerBold.Text);
    }

    [Fact]
    public void Vector_bullet_list_with_wrapped_lines_stays_list_item_not_quote()
    {
        var st = new Stats(10, [50, 50], [450, 450], [20]);
        var lines = new List<Ln>
        {
            new(500, 490, 90, 420, 10, "Data privacy. Location info is sensitive data.", "", false, HasBullet: true),
            new(486, 476, 90, 420, 10, "We need to comply with GDPR and CCPA regulations.", "", false, HasBullet: false),
            new(472, 462, 90, 420, 10, "High availability. Handle spikes in traffic.", "", false, HasBullet: true),
        };
        var blocks = SplitBlock(lines, 10).ToList();
        Assert.Equal(2, blocks.Count);
        Assert.Equal(ElementType.ListItem, Classify(new Feat(0, 800, blocks[0]), st, []).Type);
        Assert.Equal(ElementType.ListItem, Classify(new Feat(0, 800, blocks[1]), st, []).Type);
    }

    [Fact]
    public void Distinct_links_are_not_merged_in_split_or_batch()
    {
        var l1 = new ElementLink(TargetPage: 8, Color: "#0000ED", Underline: true);
        var l2 = new ElementLink(TargetPage: 13, Color: "#0000ED", Underline: true);
        var split = SplitBlock([
            new(700, 688, 70, 200, 12, "FOREWORD", "", false, LineLink: l1),
            new(684, 672, 70, 300, 12, "Chapter 1. Proximity Service", "", false, LineLink: l2),
        ], 12).ToList();
        Assert.Equal(2, split.Count);

        var batched = Batch([
            new(ElementType.Paragraph, "FOREWORD", Alignment: Alignment.Left, Box: new(700, 688, 70, 200), Link: l1),
            new(ElementType.Paragraph, "Chapter 1", Alignment: Alignment.Left, Box: new(684, 672, 70, 300), Link: l2),
        ], 1500);
        Assert.Equal(2, batched.Count);
    }

    [Fact]
    public void Page_number_detection_matches_original_presence()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        // PDF sem números de página -> HasPageNumber == false em todas.
        var noNumPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(noNumPath, Document.Create(d =>
        {
            for (int k = 0; k < 4; k++)
                d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(50); p.Content().Text($"Chapter {k + 1} content without pagination."); });
        }).GeneratePdf());

        // PDF com capa só de imagem + 4 páginas numeradas -> capa false, páginas 2..5 true.
        var numPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(numPath, Document.Create(d =>
        {
            d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Content().Image(png); });
            for (int k = 0; k < 4; k++)
                d.Page(p =>
                {
                    p.Size(QuestPDF.Helpers.PageSizes.A4);
                    p.Margin(50);
                    p.Content().Text($"Body text on page {k + 2} with enough words.");
                    p.Footer().AlignCenter().Text($"{k + 2}");
                });
        }).GeneratePdf());

        try
        {
            var noNum = new PdfReader().Read(noNumPath);
            Assert.All(noNum.Pages, pg => Assert.False(pg.HasPageNumber));

            var withNum = new PdfReader().Read(numPath);
            Assert.False(withNum.Pages[0].HasPageNumber);
            Assert.All(withNum.Pages.Skip(1), pg => Assert.True(pg.HasPageNumber));
        }
        finally
        {
            File.Delete(noNumPath);
            File.Delete(numPath);
        }
    }
}
