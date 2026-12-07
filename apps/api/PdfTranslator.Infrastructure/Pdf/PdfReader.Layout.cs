using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Ordem de leitura por XY-cut recursivo. O PdfWriter usa o mesmo Cut para pôr cada coluna no seu lugar.
public partial class PdfReader
{
    // Coluna mais estreita que isso (fração da largura da região) não conta como coluna: número de página no sumário,
    // ícone ao lado do texto. Esses casos ficam na ordem por faixas (RowOrder), que mantém a linha junta.
    const double MinColumnShare = .2;

    internal static IEnumerable<T> ReadingOrder<T>(IEnumerable<(Box Box, T Item)> xs) => Order(xs.ToList()).Select(x => x.Item);

    static IEnumerable<(Box Box, T Item)> Order<T>(List<(Box Box, T Item)> xs)
    {
        var parts = Cut(xs, x => x.Box, out _);
        return parts.Count > 1 ? parts.SelectMany(Order) : RowOrder(xs);
    }

    /// <summary>
    /// Tenta primeiro separar colunas (faixa vertical vazia que atravessa a região toda); senão tira a faixa de cima
    /// (primeira faixa horizontal vazia) e deixa o resto para a próxima chamada, que de novo tenta colunas primeiro.
    /// Cortar só a primeira faixa evita ler L1 R1 L2 R2 quando os parágrafos das duas colunas terminam na mesma altura.
    /// Devolve uma parte só quando não dá para cortar. Cada parte mantém a ordem de entrada.
    /// </summary>
    internal static List<List<T>> Cut<T>(List<T> xs, Func<T, Box> box, out bool vertical)
    {
        vertical = false;
        if (xs.Count < 2) return [xs];
        var band = new int[xs.Count];
        List<List<T>> Parts(int n) => [.. Enumerable.Range(0, n).Select(k => xs.Where((_, i) => band[i] == k).ToList())];

        int cols = 0;
        double right = double.MinValue;
        foreach (var i in Enumerable.Range(0, xs.Count).OrderBy(i => box(xs[i]).Left))
        {
            if (cols == 0 || box(xs[i]).Left >= right) cols++;
            band[i] = cols - 1;
            right = Math.Max(right, box(xs[i]).Right);
        }
        if (cols > 1)
        {
            var parts = Parts(cols);
            double minW = MinColumnShare * (xs.Max(x => box(x).Right) - xs.Min(x => box(x).Left));
            if (parts.All(p => p.Max(x => box(x).Right) - p.Min(x => box(x).Left) >= minW)) { vertical = true; return parts; }
        }

        double bottom = double.MaxValue;
        bool cut = false;
        foreach (var i in Enumerable.Range(0, xs.Count).OrderByDescending(i => box(xs[i]).Top))
        {
            if (!cut && box(xs[i]).Top < bottom && bottom != double.MaxValue) cut = true;
            band[i] = cut ? 1 : 0;
            bottom = Math.Min(bottom, box(xs[i]).Bottom);
        }
        return cut ? Parts(2) : [xs];
    }

    // Topo → base, esquerda → direita. Blocos que se sobrepõem em mais de metade da altura menor estão na mesma linha
    // (em fonte grande, o topo de "for" e de "apps" difere por causa das ascendentes).
    static IEnumerable<(Box Box, T Item)> RowOrder<T>(List<(Box Box, T Item)> xs)
    {
        var rows = new List<List<(Box Box, T Item)>>();
        foreach (var x in xs.OrderByDescending(x => x.Box.Top))
        {
            if (rows.Count > 0 && SameRow(rows[^1][0].Box, x.Box)) rows[^1].Add(x);
            else rows.Add([x]);
        }
        return rows.SelectMany(row => row.OrderBy(x => x.Box.Left));
    }

    // Também usado pelo PdfWriter para pôr lado a lado o que estava lado a lado.
    internal static bool SameRow(Box a, Box b) => Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom) > .5 * Math.Min(a.Height, b.Height);
}
