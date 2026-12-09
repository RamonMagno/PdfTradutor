using System.Drawing;
using System.Text.RegularExpressions;
using PdfTranslator.Domain.Documents;
using SkiaSharp;
using UglyToad.PdfPig.Content;

namespace PdfTranslator.Infrastructure.Pdf;

// O que não se traduz e o QuestPDF não redesenha (fórmulas, diagramas vetoriais) vira uma imagem recortada do original.
public partial class PdfReader
{
    // Fontes de fórmula do TeX (CMMI, CMSY, CMEX, MSAM/MSBM), Symbol, Cambria Math, STIX, MathType (MT Extra).
    static readonly Regex MathFont = new(@"CMMI|CMSY|CMEX|MSAM|MSBM|Symbol|Math|STIX|MT\s?Extra|Euclid", RegexOptions.IgnoreCase);

    const int SnapshotDpi = 150;
    const int MinFigureShapes = 8;
    const int MinFigureInnerShapes = 4;
    const double MinFigureAreaShare = .03;
    const int MaxWordsPerLabelLine = 8;

    /// <summary>
    /// Diagramas vetoriais: grupos de traços/formas que se tocam, com 8+ formas, 4+ delas internas (nem linha fina nem do
    /// tamanho do grupo: moldura, fundo e sublinhado de link não contam) e 3%+ da página. Fica de fora o que está dentro de
    /// tabela, fundo de página, fundo de bloco de código (palavras em maioria mono) e caixa de texto ("Tip", "Important":
    /// alguma linha com 8+ palavras, ou faixa larga e baixa). Devolve a caixa do diagrama, alargada para incluir as palavras que caem nela
    /// (rótulos ficam no original).
    /// </summary>
    internal static List<Box> FindFigures(Page page, List<Box> tables, List<Word> words)
    {
        double pageArea = page.Width * page.Height;
        var shapes = page.Paths
            .Where(path => !path.IsClipping)
            .SelectMany(path => path)
            .Select(subpath => subpath.GetBoundingRectangle())
            .Where(rectangle => rectangle.HasValue)
            .Select(rectangle => ToBox(rectangle!.Value))
            .Where(shape => shape.Width * shape.Height < pageArea * .5 && !tables.Any(table => Touch(table, shape)))
            .ToList();

        var figures = new List<Box>();
        foreach (var group in GroupTouching(shapes))
        {
            var groupBox = group.Aggregate((first, second) => first.Union(second));
            if (!LooksLikeDiagram(group, groupBox, page, pageArea))
            {
                continue;
            }

            var wordsInside = words.Where(word => Inside(groupBox, word) && !string.IsNullOrWhiteSpace(word.Text)).ToList();
            if (IsCodeBackground(wordsInside) || IsTextBox(wordsInside))
            {
                continue;
            }

            var figureBox = wordsInside
                .Select(word => ToBox(word.BoundingBox))
                .Aggregate(groupBox, (accumulated, wordBox) => accumulated.Union(wordBox));
            figures.Add(figureBox);
        }

        return figures;
    }

    static bool LooksLikeDiagram(List<Box> group, Box groupBox, Page page, double pageArea)
    {
        int innerShapes = group.Count(shape =>
            !IsHorizontalRule(shape)
            && !IsVerticalRule(shape)
            && shape.Width < groupBox.Width * .9
            && shape.Height < groupBox.Height * .9);

        if (group.Count < MinFigureShapes || innerShapes < MinFigureInnerShapes)
        {
            return false;
        }

        if (groupBox.Width * groupBox.Height < pageArea * MinFigureAreaShare)
        {
            return false;
        }

        // Faixa larga e baixa: caixa "Tip"/banner de link, não diagrama.
        bool isWideBanner = groupBox.Width > page.Width * .6 && groupBox.Height < 80;
        return !isWideBanner;
    }

    static bool IsCodeBackground(List<Word> words)
    {
        var letters = words.SelectMany(word => word.Letters).ToList();
        return letters.Count > 0 && IsMajority(letters.Count(letter => MonoFont.IsMatch(letter.FontName ?? "")), letters.Count);
    }

    /// <summary>Alguma linha com muitas palavras: é uma frase numa caixa de texto, não rótulos de diagrama.</summary>
    static bool IsTextBox(List<Word> words) =>
        words
            .GroupBy(word => Math.Round(word.BoundingBox.Bottom / 3))
            .Any(line => line.Count() >= MaxWordsPerLabelLine);

    // Recorte da página original em PNG. Bounds do pdfium: em pontos, origem no canto de cima (o PdfPig conta de baixo).
    // shortcut: assume CropBox = MediaBox (origem 0,0); PDF com CropBox deslocado sairia com o recorte fora do lugar.
#pragma warning disable CA1416 // PDFtoImage roda em Windows e Linux, que é onde a API roda
    internal static byte[] Snapshot(byte[] pdf, int pageIndex, double pageHeight, Box box, int dpi = SnapshotDpi)
    {
        var bounds = new RectangleF((float)box.Left, (float)(pageHeight - box.Top), (float)box.Width, (float)box.Height);
        using var bitmap = PDFtoImage.Conversion.ToImage(pdf, pageIndex, options: new(Dpi: dpi, DpiRelativeToBounds: true, Bounds: bounds));
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
#pragma warning restore CA1416

    static Element Picture(byte[] png, Box box) => new(ElementType.Image, "", png, box.Width, Box: box);
}
