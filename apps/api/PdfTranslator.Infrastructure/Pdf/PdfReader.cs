using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using PdfPigTextLine = UglyToad.PdfPig.DocumentLayoutAnalysis.TextLine;

namespace PdfTranslator.Infrastructure.Pdf;

/// <summary>
/// Lê um PDF de livro (PdfPig) e devolve elementos (títulos, parágrafos, listas, imagens...) em ordem de leitura.
/// Etapas: linhas → blocos (Docstrum) → <see cref="SplitBlock"/> → <see cref="Classify"/> (PdfReader.Classification.cs)
/// → <see cref="ReadingOrder"/> → <see cref="Batch"/> em lotes para o tradutor.
/// </summary>
public partial class PdfReader : IPdfReader
{
    const int MaxBatchChars = 1500;
    const double MinImageSide = 16; // menor que isso é ícone/decoração
    const double DefaultBodySize = 10;
    const double DefaultLineFactor = 1.2;

    // Travessão (—/–) fica de fora: em pt/es ele abre diálogo, não item de lista. [n]: lista de referências.
    internal static readonly Regex Bullet = new(@"^([•▪◦●■*]|\d{1,3}[.)]|\[\d{1,3}\]|[a-z]\))\s+");

    static readonly Regex BoldFont = new("Bold|Black|Heavy|Semibold|Demi", RegexOptions.IgnoreCase);
    static readonly Regex ItalicFont = new("Italic|Oblique|Slant|Cursive", RegexOptions.IgnoreCase);
    static readonly Regex MonoFont = new("Mono|Consol|Courier|Menlo|Code|Inconsolata", RegexOptions.IgnoreCase);
    static readonly Regex SerifFont = new(
        "Times|Garamond|Minion|Georgia|Serif|Palatino|Book|Cambria|Baskerville|Caslon|Century|Charter|Utopia|Bodoni|Didot|Sabon|Janson|Bembo|Constantia|CMR|LMRoman|Merriweather",
        RegexOptions.IgnoreCase);
    static readonly Regex PurePageNumber = new(@"^[-–—\s]*(\d{1,4}|[ivxlcdm]{1,6})[-–—\s]*$", RegexOptions.IgnoreCase);
    static readonly Regex RunningPageNumber = new(
        @"^\d{1,4}\s+\S|\S\s+\d{1,4}(\s*/\s*\d{1,4})?$|\b(page|página|pág\.?|p\.)\s*\d{1,4}\b",
        RegexOptions.IgnoreCase);

    /// <summary>Uma página extraída do PDF, antes de classificar os blocos de texto.</summary>
    record ScannedPage(
        List<List<PdfLine>> Blocks,
        List<PageImage> Images,
        List<Element> FixedElements,
        double Width,
        double Height,
        bool ImageOnly);

    record PageImage(double Top, double Bottom, double Left, double Width, byte[] Png);

    public DocumentContent Read(string path)
    {
        using var pdf = PdfDocument.Open(path);
        var originalBytes = new Lazy<byte[]>(() => File.ReadAllBytes(path)); // só lê o arquivo de novo se precisar recortar algo

        var pdfPages = pdf.GetPages().ToList();
        // Capa só de imagem num livro com texto não vai para o OCR.
        bool isScannedDocument = IsMajority(pdfPages.Count(IsImageOnly), pdfPages.Count);
        var scannedPages = pdfPages
            .Select(page => ScanPage(pdf, page, path, originalBytes, isScannedDocument))
            .ToList();

        double bodySize = MostCommonFontSize(scannedPages);

        var allBlocks = scannedPages
            .Select((page, pageIndex) => page.Blocks
                .SelectMany(lines => SplitBlock(lines, bodySize))
                .Select(lines => new PdfBlock(pageIndex, page.Height, lines))
                .ToList())
            .ToList();

        // Descarta números de página e marcadores soltos.
        var textBlocks = allBlocks
            .Select(blocks => blocks.Where(block => block.Text.Any(char.IsLetter)).ToList())
            .ToList();

        var pageEdges = PageEdges.Detect(textBlocks, bodySize);
        var pageHasNumber = allBlocks
            .Select((blocks, pageIndex) => !scannedPages[pageIndex].ImageOnly
                && blocks.Any(block => pageEdges.IsPageNumberCandidate(block, blocks.Count)))
            .ToList();
        bool hasPagination = pageHasNumber.Count(hasNumber => hasNumber) >= 3;

        var stats = ComputeBodyStats(scannedPages, textBlocks, bodySize, pageEdges);
        double typicalLineFactor = TypicalLineFactor(textBlocks, bodySize);

        var documentPages = textBlocks
            .Select((blocks, pageIndex) =>
            {
                var elements = BuildPageElements(scannedPages[pageIndex], pageIndex, blocks, stats, pageEdges, typicalLineFactor, originalBytes);
                var scannedPage = scannedPages[pageIndex];
                int parity = pageIndex % 2;
                return new DocumentPage(
                    scannedPage.Width,
                    scannedPage.Height,
                    stats.MarginLeft[parity],
                    stats.MarginRight[parity],
                    elements,
                    HasPageNumber: hasPagination && pageHasNumber[pageIndex]);
            })
            .ToList();

        return new DocumentContent(documentPages, ExtractBookmarks(pdf));
    }

    /// <summary>
    /// Extrai de uma página: tabelas e diagramas (fixos), linhas de texto agrupadas em blocos (ou OCR, se escaneada) e imagens.
    /// </summary>
    static ScannedPage ScanPage(PdfDocument pdf, Page page, string path, Lazy<byte[]> originalBytes, bool isScannedDocument)
    {
        var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters).ToList();
        var rules = Rules(page);
        var horizontalRules = rules.Where(IsHorizontalRule).ToList();

        // Tabelas e diagramas primeiro: suas palavras saem do texto corrido (senão o XY-cut lê a tabela coluna por coluna
        // e os rótulos do diagrama viram parágrafos soltos).
        var fixedElements = new List<Element>();
        var tableBoxes = new List<Box>();
        foreach (var grid in FindGrids(rules))
        {
            var wordsInTable = words.Where(word => Inside(grid.Box, word)).ToList();
            bool isDecorativeGrid = !wordsInTable.Any(word => word.Text.Any(char.IsLetter));
            if (isDecorativeGrid)
            {
                continue;
            }

            fixedElements.Add(TableElement(grid, wordsInTable));
            tableBoxes.Add(grid.Box);
            words = words.Except(wordsInTable).ToList();
        }

        var figureBoxes = FindFigures(page, tableBoxes, words);
        foreach (var figureBox in figureBoxes)
        {
            var snapshot = Snapshot(originalBytes.Value, page.Number - 1, page.Height, figureBox);
            fixedElements.Add(Picture(snapshot, figureBox));
            words = words.Where(word => !Inside(figureBox, word)).ToList();
        }

        bool isImageOnly = IsImageOnly(page);
        bool isScanned = isScannedDocument && isImageOnly;

        List<List<PdfLine>> blocks;
        List<PageImage> images;
        if (isScanned)
        {
            // Página escaneada: a imagem é a própria página, que vira texto pelo OCR.
            blocks = ParseTsv(OcrTsv(path, originalBytes.Value, page), page.Height, OcrDpi);
            images = [];
        }
        else
        {
            var pageLinks = ExtractLinks(pdf, page, horizontalRules);
            var vectorBullets = FindVectorBullets(page, tableBoxes, figureBoxes);
            blocks = ExtractTextBlocks(words, pageLinks, vectorBullets);
            images = ExtractImages(page);
        }

        return new ScannedPage(blocks, images, fixedElements, page.Width, page.Height, isImageOnly);
    }

    /// <summary>Blocos do Docstrum, cada um com as linhas em ordem de leitura.</summary>
    static List<List<PdfLine>> ExtractTextBlocks(List<Word> words, List<PageLink> pageLinks, List<Box> vectorBullets)
    {
        if (words.Count == 0)
        {
            return [];
        }

        return DocstrumBoundingBoxes.Instance.GetBlocks(words)
            .Select(block =>
            {
                var lines = block.TextLines
                    .Where(textLine => textLine.Words.Any(word => word.Letters.Count > 0))
                    .Select(textLine => ToPdfLine(textLine, pageLinks, vectorBullets))
                    .Where(line => line.Text.Length > 0)
                    .Select(line => (new Box(line.Top, line.Bottom, line.Left, line.Right), line))
                    .ToList();
                return RowOrder(lines).Select(item => item.Item).ToList();
            })
            .Where(lines => lines.Count > 0)
            .ToList();
    }

    /// <summary>Imagens da página que o QuestPDF consegue decodificar, recortadas aos limites da página.</summary>
    static List<PageImage> ExtractImages(Page page)
    {
        var images = new List<PageImage>();
        foreach (var image in page.GetImages())
        {
            double top = Math.Clamp(image.BoundingBox.Top, 0, page.Height);
            double bottom = Math.Clamp(image.BoundingBox.Bottom, 0, page.Height);
            double left = Math.Clamp(image.BoundingBox.Left, 0, page.Width);
            double right = Math.Clamp(image.BoundingBox.Right, 0, page.Width);
            if (right - left < MinImageSide || top - bottom < MinImageSide)
            {
                continue;
            }

            byte[] bytes = image.TryGetPng(out var png) ? png : image.RawBytes.ToArray();
            if (!CanDecodeImage(bytes))
            {
                continue;
            }

            images.Add(new PageImage(top, bottom, left, right - left, bytes));
        }

        return images;
    }

    static bool CanDecodeImage(byte[] bytes)
    {
        try
        {
            QuestPDF.Infrastructure.Image.FromBinaryData(bytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Tamanho de fonte do corpo do texto: o que cobre mais caracteres no documento.</summary>
    static double MostCommonFontSize(List<ScannedPage> scannedPages)
    {
        var charCountBySize = new Dictionary<double, int>();
        foreach (var line in scannedPages.SelectMany(page => page.Blocks).SelectMany(lines => lines))
        {
            double size = RoundToHalf(line.Size);
            charCountBySize[size] = charCountBySize.GetValueOrDefault(size) + line.Text.Length;
        }

        return charCountBySize.Count > 0 ? charCountBySize.MaxBy(entry => entry.Value).Key : DefaultBodySize;
    }

    static BodyStats ComputeBodyStats(List<ScannedPage> scannedPages, List<List<PdfBlock>> textBlocks, double bodySize, PageEdges pageEdges)
    {
        var bodyLines = scannedPages
            .SelectMany((page, pageIndex) => page.Blocks
                .SelectMany(lines => lines)
                .Where(line => IsBodySize(line.Size, bodySize))
                .Select(line => (Parity: pageIndex % 2, Line: line)))
            .ToList();

        // Margens por paridade de página (livros têm margens espelhadas), arredondadas de 2 em 2 pontos.
        double[] MarginsByParity(Func<PdfLine, double> side, double fallback)
        {
            double RoundedSide(PdfLine line) => Math.Round(side(line) / 2) * 2;

            double overall = MostFrequent(bodyLines.Select(item => RoundedSide(item.Line)), fallback);
            int[] parities = [0, 1];
            return parities
                .Select(parity => MostFrequent(
                    bodyLines.Where(item => item.Parity == parity).Select(item => RoundedSide(item.Line)),
                    overall))
                .ToArray();
        }

        var allBlocks = textBlocks.SelectMany(blocks => blocks).ToList();

        var headingSizes = allBlocks
            .Where(block => block.Lines.Count <= 3 && block.Size > bodySize * 1.15 && !pageEdges.IsRunning(block))
            .Select(block => block.Size)
            .Distinct()
            .OrderDescending()
            .ToList();

        // Parágrafos do corpo com 3+ linhas dizem como o livro alinha (justificado ou à esquerda).
        var bodyParagraphs = BodyParagraphs(allBlocks, bodySize);
        bool isJustified = bodyParagraphs.Count == 0
            || bodyParagraphs.Count(block => block.FlushRight) * 2 >= bodyParagraphs.Count;

        return new BodyStats(
            bodySize,
            MarginLeft: MarginsByParity(line => line.Left, fallback: 0),
            MarginRight: MarginsByParity(line => line.Right, fallback: 1000),
            headingSizes,
            isJustified);
    }

    /// <summary>Entrelinha típica dos parágrafos do corpo (mediana), usada nos blocos de uma linha só.</summary>
    static double TypicalLineFactor(List<List<PdfBlock>> textBlocks, double bodySize)
    {
        var bodyParagraphs = BodyParagraphs(textBlocks.SelectMany(blocks => blocks), bodySize);
        if (bodyParagraphs.Count == 0)
        {
            return DefaultLineFactor;
        }

        double median = bodyParagraphs.Select(block => block.LineFactor).Order().ElementAt(bodyParagraphs.Count / 2);
        return Math.Clamp(median, 1, 2);
    }

    static List<PdfBlock> BodyParagraphs(IEnumerable<PdfBlock> blocks, double bodySize) =>
        blocks
            .Where(block => block.Lines.Count >= 3 && IsBodySize(block.Size, bodySize) && !block.Lines.Any(line => line.Mono))
            .ToList();

    static bool IsBodySize(double size, double bodySize) => Math.Abs(size - bodySize) < .6;

    /// <summary>Classifica os blocos da página, junta imagens e elementos fixos, ordena para leitura e agrupa em lotes.</summary>
    static List<Element> BuildPageElements(
        ScannedPage scannedPage,
        int pageIndex,
        List<PdfBlock> blocks,
        BodyStats stats,
        PageEdges pageEdges,
        double typicalLineFactor,
        Lazy<byte[]> originalBytes)
    {
        var imageVerticalRanges = scannedPage.Images
            .Select(image => (image.Top, image.Bottom))
            .Concat(scannedPage.FixedElements
                .Where(element => element.Type == ElementType.Image)
                .Select(element => (element.Box!.Top, element.Box.Bottom)))
            .ToList();

        Element ToElement(PdfBlock block)
        {
            // Fórmula: recorte do original, não traduz.
            if (block.Lines.All(line => line.Math))
            {
                var paddedBox = new Box(block.Top + 2, block.Bottom - 2, block.Left - 2, block.Right + 2);
                var snapshot = Snapshot(originalBytes.Value, pageIndex, scannedPage.Height, paddedBox);
                return Picture(snapshot, paddedBox);
            }

            double lineHeight = block.LineFactor > 0 ? Math.Clamp(block.LineFactor, 1, 2) : typicalLineFactor;
            return Classify(block, stats, imageVerticalRanges) with
            {
                Box = new Box(block.Top, block.Bottom, block.Left, block.Right),
                FontSize = block.Size,
                LineHeight = lineHeight,
                Serif = IsMajority(block.Lines.Count(line => line.Serif), block.Lines.Count),
            };
        }

        var imageElements = scannedPage.Images.Select(image => new Element(
            ElementType.Image,
            "",
            image.Png,
            image.Width,
            Box: new Box(image.Top, image.Bottom, image.Left, image.Left + image.Width)));

        var orderedElements = ReadingOrder(blocks
                .Where(block => !pageEdges.IsRunning(block))
                .Select(ToElement)
                .Concat(imageElements)
                .Concat(scannedPage.FixedElements)
                .Select(element => (element.Box!, element)))
            .ToList();

        // Notas de rodapé vão para o fim da página de origem.
        var footnotesLast = orderedElements
            .Where(element => element.Type != ElementType.Footnote)
            .Concat(orderedElements.Where(element => element.Type == ElementType.Footnote))
            .ToList();
        return Batch(footnotesLast, MaxBatchChars);
    }

    /// <summary>
    /// Cabeçalho/rodapé corrido: mesmo texto (ignorando números) em 3+ páginas, no topo ou na base. A posição protege "Capítulo N".
    /// Título maior que o corpo não é cabeçalho corrido, mesmo repetido no topo (ex.: "Referências" em todo fim de capítulo).
    /// </summary>
    sealed class PageEdges(double bodySize, HashSet<string> runningTexts, HashSet<string> numberedRunningTexts)
    {
        public static PageEdges Detect(List<List<PdfBlock>> textBlocks, double bodySize)
        {
            // Conta cada texto uma vez por página.
            var runningGroups = textBlocks
                .SelectMany(blocks => blocks
                    .Where(block => IsAtEdge(block, bodySize))
                    .GroupBy(block => WithoutDigits(block.Text))
                    .Select(group => group.First()))
                .GroupBy(block => WithoutDigits(block.Text))
                .Where(group => group.Count() >= 3)
                .ToList();

            // Cabeçalho/rodapé corrido que realmente contém número de página (na ponta ou com "Page/Página", variando entre páginas).
            var numberedGroups = runningGroups.Where(group =>
                group.All(block => RunningPageNumber.IsMatch(block.Text.Trim()))
                && group.Select(block => block.Text.Trim()).Distinct().Count() >= 2);

            return new PageEdges(
                bodySize,
                runningGroups.Select(group => group.Key).ToHashSet(),
                numberedGroups.Select(group => group.Key).ToHashSet());
        }

        static bool IsAtEdge(PdfBlock block, double bodySize)
        {
            bool isNearTopOrBottom = block.Top > block.PageHeight * .88 || block.Bottom < block.PageHeight * .12;
            return isNearTopOrBottom && block.Size <= bodySize * 1.15;
        }

        public bool IsRunning(PdfBlock block) =>
            IsAtEdge(block, bodySize) && runningTexts.Contains(WithoutDigits(block.Text));

        /// <summary>Número isolado (arábico/romano) ou cabeçalho/rodapé numerado, nas bordas da página.</summary>
        public bool IsPageNumberCandidate(PdfBlock block, int blocksOnPage)
        {
            if (!IsAtEdge(block, bodySize) || block.Lines.Count != 1)
            {
                return false;
            }

            if (PurePageNumber.IsMatch(block.Text.Trim()))
            {
                return true;
            }

            return blocksOnPage >= 2 && numberedRunningTexts.Contains(WithoutDigits(block.Text));
        }

        static string WithoutDigits(string text) => new(text.Where(character => !char.IsDigit(character)).ToArray());
    }

    internal static PdfLine ToPdfLine(PdfPigTextLine textLine, List<PageLink>? links = null, List<Box>? vectorBullets = null)
    {
        // Em fonte grande o Docstrum às vezes embaralha a ordem das palavras.
        var words = textLine.Words.OrderBy(word => word.BoundingBox.Left).ToList();
        var styledWords = words.Select(word => ToStyledWord(word, links)).ToList();
        var letters = words.SelectMany(word => word.Letters).ToList();
        var lineBox = textLine.BoundingBox;

        var firstLink = styledWords.Count > 0 ? styledWords[0].Link : null;
        bool wholeLineIsOneLink = firstLink != null && styledWords.All(word => word.Link == firstLink);

        int mathLetters = letters.Count(letter => MathFont.IsMatch(letter.FontName ?? ""));
        // Fórmula: 30%+ das letras em fonte matemática (dígitos e "=" costumam vir na fonte do texto).
        bool isMath = mathLetters * 10 >= letters.Count * 3;

        var line = new PdfLine(
            lineBox.Top,
            lineBox.Bottom,
            lineBox.Left,
            lineBox.Right,
            Size: letters.Average(letter => letter.PointSize),
            Text: string.Join(" ", words.Select(word => word.Text)).Trim(),
            BoldTerm: string.Join(" ", styledWords.TakeWhile(word => word.Bold).Select(word => word.Text)),
            AllBold: styledWords.All(word => word.Bold),
            Mono: IsMajority(letters.Count(letter => MonoFont.IsMatch(letter.FontName ?? "")), letters.Count),
            Math: isMath,
            Serif: IsMajority(letters.Count(letter => IsSerif(letter.FontName)), letters.Count),
            Baseline: MostFrequent(letters.Select(letter => Math.Round(letter.StartBaseLine.Y, 1)), lineBox.Bottom),
            AllItalic: styledWords.All(word => word.Italic),
            HasBullet: false,
            LineLink: wholeLineIsOneLink ? firstLink : null,
            Words: styledWords);

        bool hasVectorBullet = vectorBullets != null && HasVectorBulletLeft(line, vectorBullets);
        return hasVectorBullet ? line with { HasBullet = true } : line;
    }

    static StyledWord ToStyledWord(Word word, List<PageLink>? links)
    {
        bool isBold = IsMajority(word.Letters.Count(IsBoldLetter), word.Letters.Count);
        bool isItalic = IsMajority(word.Letters.Count(IsItalicLetter), word.Letters.Count);
        var link = links?.FirstOrDefault(pageLink => InsideBox(pageLink.Box, word.BoundingBox))?.Link;
        return new StyledWord(word.Text, isBold, isItalic, link);
    }

    static bool IsSerif(string? fontName) =>
        fontName != null && SerifFont.IsMatch(fontName) && !fontName.Contains("Sans", StringComparison.OrdinalIgnoreCase);

    static bool IsBoldLetter(Letter letter) => BoldFont.IsMatch(letter.FontName ?? "") || letter.FontDetails?.IsBold == true;

    static bool IsItalicLetter(Letter letter) => ItalicFont.IsMatch(letter.FontName ?? "") || letter.FontDetails?.IsItalic == true;

    static bool IsMajority(int count, int total) => count * 2 > total;

    // Docstrum às vezes junta parágrafos, subtítulos, entradas de sumário, itens de lista ou glossário num bloco só.
    internal static IEnumerable<List<PdfLine>> SplitBlock(List<PdfLine> lines, double bodySize)
    {
        double blockLeft = lines.Min(line => line.Left);
        var current = new List<PdfLine>();

        foreach (var line in lines)
        {
            if (current.Count > 0 && StartsNewBlock(current, line, blockLeft, bodySize))
            {
                yield return current;
                current = [];
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            yield return current;
        }
    }

    static bool StartsNewBlock(List<PdfLine> current, PdfLine line, double blockLeft, double bodySize)
    {
        var first = current[0];
        var previous = current[^1];

        // Código e fórmula nunca se misturam com texto.
        if (line.Mono != previous.Mono || line.Math != previous.Math)
        {
            return true;
        }

        // Título colado no texto.
        if (Math.Abs(line.Size - previous.Size) > previous.Size * .15)
        {
            return true;
        }

        // Linhas de sumário/links com destinos distintos.
        if (line.LineLink != previous.LineLink)
        {
            return true;
        }

        // Em código, recuo é indentação e "*" não é marcador.
        if (line.Mono)
        {
            return false;
        }

        if (Bullet.IsMatch(line.Text) || line.HasBullet)
        {
            return true;
        }

        double indent = line.Left - blockLeft;
        bool firstLineIndent = !Bullet.IsMatch(first.Text)
            && !first.HasBullet
            && indent > bodySize * .8
            && indent < bodySize * 4
            && previous.Left - blockLeft < bodySize * .5;

        bool isNewGlossaryTerm = line.BoldTerm.Length > 0 && !line.AllBold && first.BoldTerm.Length > 0 && !first.AllBold;

        bool previousEndsBold = previous.Words is { Count: > 0 } previousWords && previousWords[^1].Bold;
        bool lineStartsBold = line.Words is { Count: > 0 } lineWords && lineWords[0].Bold;

        bool followsBoldHeading = current.Count <= 3
            && current.All(currentLine => currentLine.AllBold)
            && !previous.Text.EndsWith('.')
            && !line.AllBold
            && !lineStartsBold;

        bool isBoldHeadingAfterText = !previous.AllBold
            && !previousEndsBold
            && line.AllBold
            && line.Text.Length < 120
            && !line.Text.EndsWith('.');

        return firstLineIndent || isNewGlossaryTerm || followsBoldHeading || isBoldHeadingAfterText;
    }

    internal static string JoinLines(IEnumerable<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines.Select(line => line.Trim()).Where(line => line.Length > 0))
        {
            bool endsWithHyphen = builder.Length > 0 && builder[^1] == '-';
            if (endsWithHyphen)
            {
                builder.Length--; // junta palavra hifenizada
            }
            else if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(line);
        }

        return builder.ToString();
    }

    // Junta elementos consecutivos do mesmo tipo e alinhamento em lotes ≤ max (menos chamadas ao modelo) e títulos quebrados em vários blocos.
    // Imagens e legendas ficam sozinhas. Texto só junta se as caixas se sobrepõem na horizontal (não junta colunas lado a lado);
    // o lote fica com a união das caixas.
    internal static List<Element> Batch(List<Element> items, int maxChars)
    {
        var result = new List<Element>();
        foreach (var item in items)
        {
            var last = result.Count > 0 ? result[^1] : null;
            var separator = item.Type is ElementType.ListItem or ElementType.GlossaryEntry or ElementType.Code ? "\n" : "\n\n";

            if (last != null && CanJoinText(last, item) && last.Text.Length + item.Text.Length + separator.Length <= maxChars)
            {
                result[^1] = Merge(last, item, separator);
            }
            else if (last != null && IsBrokenHeading(last, item))
            {
                result[^1] = Merge(last, item, " "); // título quebrado em blocos, mesmo com alinhamentos diferentes
            }
            else
            {
                result.Add(item with { });
            }
        }

        return result;
    }

    static bool HaveNoLinks(Element first, Element second) =>
        first.Link == null && second.Link == null && first.InlineLinks == null && second.InlineLinks == null;

    static bool CanJoinText(Element last, Element item)
    {
        bool isJoinableType = item.Type is ElementType.Paragraph or ElementType.Quote or ElementType.Footnote
            or ElementType.ListItem or ElementType.GlossaryEntry or ElementType.Code;

        return isJoinableType
            && last.Type == item.Type
            && last.Alignment == item.Alignment
            && last.Bold == item.Bold
            && last.Italic == item.Italic
            && HaveNoLinks(last, item)
            && (last.Box == null || item.Box == null || last.Box.OverlapsHorizontally(item.Box));
    }

    static bool IsBrokenHeading(Element last, Element item) =>
        last.Type == item.Type
        && HaveNoLinks(last, item)
        && item.Type is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3;

    // ParagraphGap: média dos vãos entre as partes juntadas (o PdfWriter reproduz esse espaço entre parágrafos/itens).
    static Element Merge(Element first, Element second, string separator)
    {
        bool bothHaveBoxes = first.Box != null && second.Box != null;
        var mergedBox = bothHaveBoxes ? first.Box!.Union(second.Box!) : first.Box ?? second.Box;

        double paragraphGap = first.ParagraphGap;
        if (separator != " " && bothHaveBoxes)
        {
            double gap = Math.Max(0, first.Box!.Bottom - second.Box!.Top);
            paragraphGap = first.ParagraphGap > 0 ? (first.ParagraphGap + gap) / 2 : gap;
        }

        return first with
        {
            Text = first.Text + separator + second.Text,
            Box = mergedBox,
            FontSize = Math.Max(first.FontSize, second.FontSize),
            HasMarkup = first.HasMarkup || second.HasMarkup,
            ParagraphGap = paragraphGap,
        };
    }
}
