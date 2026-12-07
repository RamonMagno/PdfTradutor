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

    /// <summary>
    /// Diagramas vetoriais: grupos de traços/formas que se tocam, com 8+ formas, 4+ delas internas (nem linha fina nem do
    /// tamanho do grupo: moldura, fundo e sublinhado de link não contam) e 3%+ da página. Fica de fora o que está dentro de
    /// tabela, fundo de página, fundo de bloco de código (palavras em maioria mono) e caixa de texto ("Tip", "Important":
    /// alguma linha com 8+ palavras, ou faixa larga e baixa). Devolve a caixa do diagrama, alargada para incluir as palavras que caem nela
    /// (rótulos ficam no original).
    /// </summary>
    internal static List<Box> FindFigures(Page page, List<Box> tables, List<Word> words)
    {
        double area = page.Width * page.Height;
        var shapes = page.Paths.Where(p => !p.IsClipping).SelectMany(p => p).Select(sp => sp.GetBoundingRectangle())
            .Where(r => r.HasValue).Select(r => ToBox(r!.Value))
            .Where(b => b.Width * b.Height < area * .5 && !tables.Any(t => Touch(t, b))).ToList();

        var parent = Enumerable.Range(0, shapes.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        for (int i = 0; i < shapes.Count; i++)
            for (int j = i + 1; j < shapes.Count; j++)
                if (Touch(shapes[i], shapes[j])) parent[Find(i)] = Find(j);

        var figures = new List<Box>();
        foreach (var g in Enumerable.Range(0, shapes.Count).GroupBy(Find).Select(g => g.Select(i => shapes[i]).ToList()))
        {
            var box = g.Aggregate((a, b) => a.Union(b));
            int inner = g.Count(b => !IsH(b) && !IsV(b) && b.Width < box.Width * .9 && b.Height < box.Height * .9);
            if (g.Count < 8 || inner < 4 || box.Width * box.Height < area * .03) continue;
            if (box.Width > page.Width * .6 && box.Height < 80) continue; // faixa larga e baixa: caixa "Tip"/banner de link, não diagrama
            var inside = words.Where(w => Inside(box, w) && !string.IsNullOrWhiteSpace(w.Text)).ToList();
            var letters = inside.SelectMany(w => w.Letters).ToList();
            if (letters.Count(l => MonoFont.IsMatch(l.FontName ?? "")) * 2 > letters.Count && letters.Count > 0) continue; // fundo de código
            if (inside.GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3)).Any(line => line.Count() >= 8)) continue; // frase: caixa de texto
            figures.Add(inside.Select(w => ToBox(w.BoundingBox)).Aggregate(box, (a, b) => a.Union(b)));
        }
        return figures;
    }

    // Recorte da página original em PNG. Bounds do pdfium: em pontos, origem no canto de cima (o PdfPig conta de baixo).
    // shortcut: assume CropBox = MediaBox (origem 0,0); PDF com CropBox deslocado sairia com o recorte fora do lugar.
#pragma warning disable CA1416 // PDFtoImage roda em Windows e Linux, que é onde a API roda
    internal static byte[] Snapshot(byte[] pdf, int pageIndex, double pageH, Box b, int dpi = SnapshotDpi)
    {
        using var bmp = PDFtoImage.Conversion.ToImage(pdf, pageIndex, options: new(Dpi: dpi, DpiRelativeToBounds: true,
            Bounds: new RectangleF((float)b.Left, (float)(pageH - b.Top), (float)b.Width, (float)b.Height)));
        using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
#pragma warning restore CA1416

    static Element Picture(byte[] png, Box b) => new(ElementType.Image, "", png, b.Width, Box: b);
}
