using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace PdfTranslator.Infrastructure.Pdf;

// Tabelas com linhas: as linhas finas desenhadas na página formam uma grade; cada célula recebe as palavras cujo centro cai nela.
// shortcut: tabela sem linhas verticais (estilo booktabs) ou sem linhas nenhuma continua como texto solto; detectar colunas pelo
// alinhamento do texto se aparecer com frequência.
public partial class PdfReader
{
    const double RuleMaxThickness = 2;
    const double RuleMinLength = 10;
    const double Snap = 3; // distância abaixo da qual duas linhas/bordas contam como a mesma

    /// <summary>Grade de tabela: bordas X da esquerda para a direita e bordas Y de cima para baixo.</summary>
    internal record Grid(double[] Xs, double[] Ys)
    {
        public Box Box => new(Ys[0], Ys[^1], Xs[0], Xs[^1]);
    }

    static bool IsHorizontalRule(Box box) => box.Height <= RuleMaxThickness && box.Width >= RuleMinLength;

    static bool IsVerticalRule(Box box) => box.Width <= RuleMaxThickness && box.Height >= RuleMinLength;

    // Traços (cada segmento de reta) e retângulos preenchidos, só os finos: horizontais e verticais.
    internal static List<Box> Rules(Page page)
    {
        var rules = new List<Box>();
        foreach (var path in page.Paths.Where(path => !path.IsClipping))
        {
            foreach (var subpath in path)
            {
                if (path.IsFilled && subpath.GetBoundingRectangle() is { } filledRectangle)
                {
                    rules.Add(ToBox(filledRectangle));
                }

                if (path.IsStroked)
                {
                    rules.AddRange(StrokeSegments(subpath, path.LineWidth));
                }
            }
        }

        return rules.Where(rule => IsHorizontalRule(rule) || IsVerticalRule(rule)).ToList();
    }

    /// <summary>Cada segmento de reta do traço, como caixa com a espessura da linha.</summary>
    static IEnumerable<Box> StrokeSegments(PdfSubpath subpath, double lineWidth)
    {
        var points = new List<PdfPoint>();
        foreach (var command in subpath.Commands)
        {
            if (command is PdfSubpath.Move move)
            {
                points.Add(move.Location);
            }
            else if (command is PdfSubpath.Line line)
            {
                if (points.Count == 0)
                {
                    points.Add(line.From);
                }

                points.Add(line.To);
            }
        }

        if (subpath.IsClosed() && points.Count > 2)
        {
            points.Add(points[0]);
        }

        double halfWidth = Math.Max(lineWidth, .5) / 2;
        for (int index = 1; index < points.Count; index++)
        {
            var start = points[index - 1];
            var end = points[index];
            yield return new Box(
                Top: Math.Max(start.Y, end.Y) + halfWidth,
                Bottom: Math.Min(start.Y, end.Y) - halfWidth,
                Left: Math.Min(start.X, end.X) - halfWidth,
                Right: Math.Max(start.X, end.X) + halfWidth);
        }
    }

    static Box ToBox(PdfRectangle rectangle) => new(
        Top: Math.Max(rectangle.Top, rectangle.Bottom),
        Bottom: Math.Min(rectangle.Top, rectangle.Bottom),
        Left: Math.Min(rectangle.Left, rectangle.Right),
        Right: Math.Max(rectangle.Left, rectangle.Right));

    /// <summary>Linhas que se tocam formam um grupo; o grupo é tabela se tem 2+ linhas e 2+ colunas.</summary>
    internal static List<Grid> FindGrids(List<Box> rules)
    {
        var grids = new List<Grid>();
        foreach (var group in GroupTouching(rules))
        {
            var groupBox = group.Aggregate((first, second) => first.Union(second));

            var rowEdges = MergeClose(group
                    .Where(IsHorizontalRule)
                    .Select(rule => (rule.Top + rule.Bottom) / 2)
                    .Append(groupBox.Top)
                    .Append(groupBox.Bottom))
                .Reverse()
                .ToArray();

            var columnEdges = MergeClose(group
                    .Where(IsVerticalRule)
                    .Select(rule => (rule.Left + rule.Right) / 2)
                    .Append(groupBox.Left)
                    .Append(groupBox.Right))
                .ToArray();

            if (rowEdges.Length >= 3 && columnEdges.Length >= 3)
            {
                grids.Add(new Grid(columnEdges, rowEdges));
            }
        }

        return grids;
    }

    /// <summary>Agrupa as caixas que se tocam, direta ou indiretamente (union-find). Grupos na ordem da primeira caixa.</summary>
    static List<List<Box>> GroupTouching(List<Box> boxes)
    {
        var parent = Enumerable.Range(0, boxes.Count).ToArray();

        int FindRoot(int index)
        {
            if (parent[index] != index)
            {
                parent[index] = FindRoot(parent[index]);
            }

            return parent[index];
        }

        for (int first = 0; first < boxes.Count; first++)
        {
            for (int second = first + 1; second < boxes.Count; second++)
            {
                if (Touch(boxes[first], boxes[second]))
                {
                    parent[FindRoot(first)] = FindRoot(second);
                }
            }
        }

        return Enumerable.Range(0, boxes.Count)
            .GroupBy(FindRoot)
            .Select(group => group.Select(index => boxes[index]).ToList())
            .ToList();
    }

    static bool Touch(Box first, Box second) =>
        first.Left - Snap <= second.Right
        && second.Left - Snap <= first.Right
        && first.Bottom - Snap <= second.Top
        && second.Bottom - Snap <= first.Top;

    // Ordena e junta valores a menos de Snap um do outro (linha dupla, traço com espessura).
    static IEnumerable<double> MergeClose(IEnumerable<double> values)
    {
        double? lastKept = null;
        foreach (var value in values.Order())
        {
            if (lastKept == null || value - lastKept > Snap)
            {
                lastKept = value;
                yield return value;
            }
        }
    }

    internal static bool Inside(Box box, Word word)
    {
        var (centerX, centerY) = Center(word.BoundingBox);
        return centerX > box.Left && centerX < box.Right && centerY > box.Bottom && centerY < box.Top;
    }

    static (double X, double Y) Center(PdfRectangle rectangle) =>
        ((rectangle.Left + rectangle.Right) / 2, (rectangle.Top + rectangle.Bottom) / 2);

    /// <summary>
    /// Elemento Table: Text = células em ordem de linha, uma por linha de texto (vazias inclusive), Columns = larguras originais.
    /// </summary>
    internal static Element TableElement(Grid grid, List<Word> words)
    {
        int rowCount = grid.Ys.Length - 1;
        int columnCount = grid.Xs.Length - 1;
        var cells = Enumerable.Range(0, rowCount * columnCount).Select(_ => new List<Word>()).ToArray();

        foreach (var word in words)
        {
            var (centerX, centerY) = Center(word.BoundingBox);
            int row = Math.Clamp(Array.FindIndex(grid.Ys, 1, edgeY => centerY > edgeY) - 1, 0, rowCount - 1);
            int column = Math.Clamp(Array.FindIndex(grid.Xs, 1, edgeX => centerX < edgeX) - 1, 0, columnCount - 1);
            cells[row * columnCount + column].Add(word);
        }

        var allLetters = words.SelectMany(word => word.Letters).ToList();
        var headerLetters = cells.Take(columnCount).SelectMany(cell => cell).SelectMany(word => word.Letters).ToList();
        bool headerIsBold = headerLetters.Count > 0
            && IsMajority(headerLetters.Count(letter => BoldFont.IsMatch(letter.FontName ?? "")), headerLetters.Count);
        var columnWidths = grid.Xs.Zip(grid.Xs.Skip(1), (left, right) => right - left).ToArray();

        return new Element(
            ElementType.Table,
            string.Join("\n", cells.Select(CellText)),
            Alignment: Alignment.Left,
            Box: grid.Box,
            FontSize: RoundToHalf(allLetters.Average(letter => letter.PointSize)),
            Columns: columnWidths,
            HeaderRow: headerIsBold);
    }

    // Palavras da célula em linhas (topo → base, esquerda → direita), juntas como um parágrafo. Uma palavra está na linha se o
    // seu centro cai na altura da primeira palavra da linha (travessão e vírgula são baixos e têm o topo bem mais embaixo).
    static string CellText(List<Word> cellWords)
    {
        var lines = new List<List<Word>>();
        var visibleWords = cellWords
            .Where(word => !string.IsNullOrWhiteSpace(word.Text))
            .OrderByDescending(word => word.BoundingBox.Top);

        foreach (var word in visibleWords)
        {
            double centerY = Center(word.BoundingBox).Y;
            var lineStart = lines.Count > 0 ? lines[^1][0].BoundingBox : (PdfRectangle?)null;
            bool isOnCurrentLine = lineStart is { } start && centerY <= start.Top && centerY >= start.Bottom;

            if (isOnCurrentLine)
            {
                lines[^1].Add(word);
            }
            else
            {
                lines.Add([word]);
            }
        }

        return JoinLines(lines.Select(line => string.Join(" ", line.OrderBy(word => word.BoundingBox.Left).Select(word => word.Text))));
    }
}
