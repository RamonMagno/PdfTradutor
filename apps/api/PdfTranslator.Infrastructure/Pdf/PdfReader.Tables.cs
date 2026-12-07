using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace PdfTranslator.Infrastructure.Pdf;

// Tabelas com linhas: as linhas finas desenhadas na página formam uma grade; cada célula recebe as palavras cujo centro cai nela.
// shortcut: tabela sem linhas verticais (estilo booktabs) ou sem linhas nenhuma continua como texto solto; detectar colunas pelo
// alinhamento do texto se aparecer com frequência.
public partial class PdfReader
{
    const double RuleMaxThickness = 2, RuleMinLength = 10, Snap = 3;

    /// <summary>Grade de tabela: bordas X da esquerda para a direita e bordas Y de cima para baixo.</summary>
    internal record Grid(double[] Xs, double[] Ys)
    {
        public Box Box => new(Ys[0], Ys[^1], Xs[0], Xs[^1]);
    }

    static bool IsH(Box r) => r.Height <= RuleMaxThickness && r.Width >= RuleMinLength;
    static bool IsV(Box r) => r.Width <= RuleMaxThickness && r.Height >= RuleMinLength;

    // Traços (cada segmento de reta) e retângulos preenchidos, só os finos: horizontais e verticais.
    internal static List<Box> Rules(Page page)
    {
        var rules = new List<Box>();
        foreach (var path in page.Paths.Where(p => !p.IsClipping))
            foreach (var sp in path)
            {
                if (path.IsFilled && sp.GetBoundingRectangle() is { } r) rules.Add(ToBox(r));
                if (!path.IsStroked) continue;
                var pts = new List<PdfPoint>();
                foreach (var cmd in sp.Commands)
                    if (cmd is PdfSubpath.Move m) pts.Add(m.Location);
                    else if (cmd is PdfSubpath.Line l) { if (pts.Count == 0) pts.Add(l.From); pts.Add(l.To); }
                if (sp.IsClosed() && pts.Count > 2) pts.Add(pts[0]);
                double half = Math.Max(path.LineWidth, .5) / 2;
                for (int k = 1; k < pts.Count; k++)
                    rules.Add(new(Math.Max(pts[k - 1].Y, pts[k].Y) + half, Math.Min(pts[k - 1].Y, pts[k].Y) - half,
                        Math.Min(pts[k - 1].X, pts[k].X) - half, Math.Max(pts[k - 1].X, pts[k].X) + half));
            }
        return [.. rules.Where(r => IsH(r) || IsV(r))];
    }

    static Box ToBox(PdfRectangle r) => new(Math.Max(r.Top, r.Bottom), Math.Min(r.Top, r.Bottom), Math.Min(r.Left, r.Right), Math.Max(r.Left, r.Right));

    /// <summary>Linhas que se tocam formam um grupo; o grupo é tabela se tem 2+ linhas e 2+ colunas.</summary>
    internal static List<Grid> FindGrids(List<Box> rules)
    {
        var parent = Enumerable.Range(0, rules.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        for (int i = 0; i < rules.Count; i++)
            for (int j = i + 1; j < rules.Count; j++)
                if (Touch(rules[i], rules[j])) parent[Find(i)] = Find(j);

        var grids = new List<Grid>();
        foreach (var g in Enumerable.Range(0, rules.Count).GroupBy(Find).Select(g => g.Select(i => rules[i]).ToList()))
        {
            var box = g.Aggregate((a, b) => a.Union(b));
            var ys = Merge(g.Where(IsH).Select(r => (r.Top + r.Bottom) / 2).Append(box.Top).Append(box.Bottom)).Reverse().ToArray();
            var xs = Merge(g.Where(IsV).Select(r => (r.Left + r.Right) / 2).Append(box.Left).Append(box.Right)).ToArray();
            if (ys.Length >= 3 && xs.Length >= 3) grids.Add(new(xs, ys));
        }
        return grids;
    }

    static bool Touch(Box a, Box b) =>
        a.Left - Snap <= b.Right && b.Left - Snap <= a.Right && a.Bottom - Snap <= b.Top && b.Bottom - Snap <= a.Top;

    // Ordena e junta valores a menos de Snap um do outro (linha dupla, traço com espessura).
    static IEnumerable<double> Merge(IEnumerable<double> xs)
    {
        double? last = null;
        foreach (var x in xs.Order())
            if (last == null || x - last > Snap) { last = x; yield return x; }
    }

    internal static bool Inside(Box b, Word w)
    {
        double cx = (w.BoundingBox.Left + w.BoundingBox.Right) / 2, cy = (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2;
        return cx > b.Left && cx < b.Right && cy > b.Bottom && cy < b.Top;
    }

    /// <summary>
    /// Elemento Table: Text = células em ordem de linha, uma por linha de texto (vazias inclusive), Columns = larguras originais.
    /// </summary>
    internal static Element TableElement(Grid g, List<Word> words)
    {
        int rows = g.Ys.Length - 1, cols = g.Xs.Length - 1;
        var cells = Enumerable.Range(0, rows * cols).Select(_ => new List<Word>()).ToArray();
        foreach (var w in words)
        {
            double cx = (w.BoundingBox.Left + w.BoundingBox.Right) / 2, cy = (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2;
            int r = Math.Clamp(Array.FindIndex(g.Ys, 1, y => cy > y) - 1, 0, rows - 1);
            int c = Math.Clamp(Array.FindIndex(g.Xs, 1, x => cx < x) - 1, 0, cols - 1);
            cells[r * cols + c].Add(w);
        }
        var letters = words.SelectMany(w => w.Letters).ToList();
        var head = cells.Take(cols).SelectMany(c => c).SelectMany(w => w.Letters).ToList();
        return new(ElementType.Table, string.Join("\n", cells.Select(CellText)), null, 0, Alignment.Left, g.Box,
            R(letters.Average(l => l.PointSize)), [.. g.Xs.Zip(g.Xs.Skip(1), (a, b) => b - a)],
            head.Count > 0 && head.Count(l => BoldFont.IsMatch(l.FontName ?? "")) * 2 > head.Count);
    }

    // Palavras da célula em linhas (topo → base, esquerda → direita), juntas como um parágrafo. Uma palavra está na linha se o
    // seu centro cai na altura da primeira palavra da linha (travessão e vírgula são baixos e têm o topo bem mais embaixo).
    static string CellText(List<Word> ws)
    {
        var lines = new List<List<Word>>();
        foreach (var w in ws.Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderByDescending(w => w.BoundingBox.Top))
        {
            double cy = (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2;
            if (lines.Count > 0 && cy <= lines[^1][0].BoundingBox.Top && cy >= lines[^1][0].BoundingBox.Bottom) lines[^1].Add(w);
            else lines.Add([w]);
        }
        return JoinLines(lines.Select(l => string.Join(" ", l.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text))));
    }
}
