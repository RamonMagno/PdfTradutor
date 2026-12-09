using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Ordem de leitura por XY-cut recursivo. O PdfWriter usa o mesmo Cut para pôr cada coluna no seu lugar.
public partial class PdfReader
{
    // Coluna mais estreita que isso (fração da largura da região) não conta como coluna: número de página no sumário,
    // ícone ao lado do texto. Esses casos ficam na ordem por faixas (RowOrder), que mantém a linha junta.
    const double MinColumnShare = .2;

    internal static IEnumerable<T> ReadingOrder<T>(IEnumerable<(Box Box, T Item)> items) =>
        Order(items.ToList()).Select(entry => entry.Item);

    static IEnumerable<(Box Box, T Item)> Order<T>(List<(Box Box, T Item)> items)
    {
        var parts = Cut(items, entry => entry.Box, out _);
        return parts.Count > 1 ? parts.SelectMany(Order) : RowOrder(items);
    }

    /// <summary>
    /// Tenta primeiro separar colunas (faixa vertical vazia que atravessa a região toda); senão tira a faixa de cima
    /// (primeira faixa horizontal vazia) e deixa o resto para a próxima chamada, que de novo tenta colunas primeiro.
    /// Cortar só a primeira faixa evita ler L1 R1 L2 R2 quando os parágrafos das duas colunas terminam na mesma altura.
    /// Devolve uma parte só quando não dá para cortar. Cada parte mantém a ordem de entrada.
    /// </summary>
    internal static List<List<T>> Cut<T>(List<T> items, Func<T, Box> getBox, out bool vertical)
    {
        vertical = false;
        if (items.Count < 2)
        {
            return [items];
        }

        var columns = SplitIntoColumns(items, getBox);
        if (columns.Count > 1)
        {
            double regionWidth = items.Max(item => getBox(item).Right) - items.Min(item => getBox(item).Left);
            double minColumnWidth = MinColumnShare * regionWidth;
            bool allColumnsWideEnough = columns.All(column =>
                column.Max(item => getBox(item).Right) - column.Min(item => getBox(item).Left) >= minColumnWidth);

            if (allColumnsWideEnough)
            {
                vertical = true;
                return columns;
            }
        }

        return SplitTopBand(items, getBox);
    }

    /// <summary>Da esquerda para a direita: um item que começa depois de tudo o que veio antes abre uma coluna nova.</summary>
    static List<List<T>> SplitIntoColumns<T>(List<T> items, Func<T, Box> getBox)
    {
        var columnOf = new int[items.Count];
        int columnCount = 0;
        double rightmostEdge = double.MinValue;

        foreach (var index in Enumerable.Range(0, items.Count).OrderBy(index => getBox(items[index]).Left))
        {
            var box = getBox(items[index]);
            if (columnCount == 0 || box.Left >= rightmostEdge)
            {
                columnCount++;
            }

            columnOf[index] = columnCount - 1;
            rightmostEdge = Math.Max(rightmostEdge, box.Right);
        }

        return GroupByPart(items, columnOf, columnCount);
    }

    /// <summary>De cima para baixo: o primeiro item que começa abaixo de tudo o que veio antes inicia a segunda parte.</summary>
    static List<List<T>> SplitTopBand<T>(List<T> items, Func<T, Box> getBox)
    {
        var partOf = new int[items.Count];
        double lowestBottom = double.MaxValue;
        bool foundGap = false;

        foreach (var index in Enumerable.Range(0, items.Count).OrderByDescending(index => getBox(items[index]).Top))
        {
            var box = getBox(items[index]);
            if (!foundGap && lowestBottom != double.MaxValue && box.Top < lowestBottom)
            {
                foundGap = true;
            }

            partOf[index] = foundGap ? 1 : 0;
            lowestBottom = Math.Min(lowestBottom, box.Bottom);
        }

        return foundGap ? GroupByPart(items, partOf, 2) : [items];
    }

    static List<List<T>> GroupByPart<T>(List<T> items, int[] partOf, int partCount) =>
        Enumerable.Range(0, partCount)
            .Select(part => items.Where((_, index) => partOf[index] == part).ToList())
            .ToList();

    // Topo → base, esquerda → direita. Blocos que se sobrepõem em mais de metade da altura menor estão na mesma linha
    // (em fonte grande, o topo de "for" e de "apps" difere por causa das ascendentes).
    static IEnumerable<(Box Box, T Item)> RowOrder<T>(List<(Box Box, T Item)> items)
    {
        var rows = new List<List<(Box Box, T Item)>>();
        foreach (var entry in items.OrderByDescending(entry => entry.Box.Top))
        {
            if (rows.Count > 0 && SameRow(rows[^1][0].Box, entry.Box))
            {
                rows[^1].Add(entry);
            }
            else
            {
                rows.Add([entry]);
            }
        }

        return rows.SelectMany(row => row.OrderBy(entry => entry.Box.Left));
    }

    // Também usado pelo PdfWriter para pôr lado a lado o que estava lado a lado.
    internal static bool SameRow(Box first, Box second)
    {
        double verticalOverlap = Math.Min(first.Top, second.Top) - Math.Max(first.Bottom, second.Bottom);
        return verticalOverlap > .5 * Math.Min(first.Height, second.Height);
    }
}
