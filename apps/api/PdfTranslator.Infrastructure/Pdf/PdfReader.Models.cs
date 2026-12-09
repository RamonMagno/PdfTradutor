using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Estruturas intermediárias da leitura (não saem do PdfReader).
public partial class PdfReader
{
    /// <summary>
    /// Uma linha do PDF. BoldTerm = palavras iniciais em negrito (termo de glossário / título embutido). Mono = fonte de código.
    /// Math = fonte de fórmula. Baseline = linha de base mais comum (0 quando não há, como no OCR).
    /// </summary>
    internal record PdfLine(
        double Top,
        double Bottom,
        double Left,
        double Right,
        double Size,
        string Text,
        string BoldTerm,
        bool AllBold,
        bool Mono = false,
        bool Math = false,
        bool Serif = false,
        double Baseline = 0,
        bool AllItalic = false,
        bool HasBullet = false,
        ElementLink? LineLink = null,
        List<StyledWord>? Words = null);

    /// <summary>Um bloco de linhas (parágrafo, título, item...) de uma página, antes de virar Element.</summary>
    internal record PdfBlock(int Page, double PageHeight, List<PdfLine> Lines)
    {
        public double Top => Lines.Max(line => line.Top);
        public double Bottom => Lines.Min(line => line.Bottom);
        public double Left => Lines.Min(line => line.Left);
        public double Right => Lines.Max(line => line.Right);
        public double Size => RoundToHalf(Lines.Average(line => line.Size));
        public string Text => JoinLines(Lines.Select(line => line.Text));
        public bool AllBold => Lines.All(line => line.AllBold);
        public bool AllItalic => Lines.All(line => line.AllItalic);

        public ElementLink? LineLink
        {
            get
            {
                var firstLink = Lines[0].LineLink;
                bool allLinesShareLink = firstLink != null && Lines.All(line => line.LineLink == firstLink);
                return allLinesShareLink ? firstLink : null;
            }
        }

        /// <summary>
        /// Entrelinha em múltiplos do tamanho da fonte: quartil inferior da distância entre linhas de base seguidas (vãos entre
        /// itens e parágrafos dentro do bloco ficam de fora); sem linha de base (OCR), entre topos. 0 com uma linha só.
        /// </summary>
        public double LineFactor
        {
            get
            {
                if (Lines.Count < 2 || Size <= 0)
                {
                    return 0;
                }

                var distances = Lines.Zip(Lines.Skip(1), (upper, lower) =>
                    upper.Baseline != 0 && lower.Baseline != 0
                        ? upper.Baseline - lower.Baseline
                        : upper.Top - lower.Top);

                double lowerQuartile = distances.Order().ElementAt((Lines.Count - 2) / 4);
                return lowerQuartile / Size;
            }
        }

        /// <summary>Margem direita reta: todas as linhas menos a última terminam na mesma borda.</summary>
        public bool FlushRight => Lines.SkipLast(1).All(line => Right - line.Right < 3);
    }

    /// <summary>
    /// Medidas do corpo do texto. Margens por paridade de página (índice 0 = páginas pares, 1 = ímpares): livros têm margens espelhadas.
    /// HeadingSizes = tamanhos de título, do maior para o menor.
    /// Justified: os parágrafos do livro são justificados (senão alinhados à esquerda, com a direita irregular).
    /// </summary>
    internal record BodyStats(double Body, double[] MarginLeft, double[] MarginRight, List<double> HeadingSizes, bool Justified = true);

    internal static double RoundToHalf(double value) => Math.Round(value * 2) / 2;

    /// <summary>Valor mais frequente (no empate, o menor); <paramref name="fallback"/> se não houver valores.</summary>
    internal static double MostFrequent(IEnumerable<double> values, double fallback) =>
        values
            .GroupBy(value => value)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => group.Key)
            .DefaultIfEmpty(fallback)
            .First();
}
