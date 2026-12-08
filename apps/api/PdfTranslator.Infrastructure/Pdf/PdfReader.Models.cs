using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Estruturas intermediárias da leitura (não saem do PdfReader).
public partial class PdfReader
{
    // Uma linha do PDF. BoldTerm = palavras iniciais em negrito (termo de glossário / título embutido). Mono = fonte de código.
    internal record Ln(double Top, double Bottom, double Left, double Right, double Size, string Text, string BoldTerm, bool AllBold,
        bool Mono = false, bool Math = false, bool Serif = false, double Baseline = 0,
        bool AllItalic = false, bool HasBullet = false, ElementLink? LineLink = null, List<StyledWord>? Words = null);

    internal record Feat(int Page, double PageH, List<Ln> Lines)
    {
        public double Top => Lines.Max(l => l.Top);
        public double Bottom => Lines.Min(l => l.Bottom);
        public double Left => Lines.Min(l => l.Left);
        public double Right => Lines.Max(l => l.Right);
        public double Size => R(Lines.Average(l => l.Size));
        public string Text => JoinLines(Lines.Select(l => l.Text));
        public bool AllBold => Lines.All(l => l.AllBold);
        public bool AllItalic => Lines.All(l => l.AllItalic);
        public ElementLink? LineLink => Lines[0].LineLink != null && Lines.All(l => l.LineLink == Lines[0].LineLink) ? Lines[0].LineLink : null;
        // Entrelinha em múltiplos do tamanho da fonte: quartil inferior da distância entre linhas de base seguidas (vãos entre
        // itens e parágrafos dentro do bloco ficam de fora); sem linha de base (OCR), entre topos. 0 com uma linha só.
        public double LineFactor => Lines.Count < 2 || Size <= 0 ? 0
            : Lines.Zip(Lines.Skip(1), (a, b) => a.Baseline != 0 && b.Baseline != 0 ? a.Baseline - b.Baseline : a.Top - b.Top)
                .Order().ElementAt((Lines.Count - 2) / 4) / Size;
        // Margem direita reta: todas as linhas menos a última terminam na mesma borda.
        public bool FlushRight => Lines.SkipLast(1).All(l => Right - l.Right < 3);
    }
    // Medidas do corpo do texto. Margens por paridade de página: livros têm margens espelhadas.
    // Justified: os parágrafos do livro são justificados (senão alinhados à esquerda, com a direita irregular).
    internal record Stats(double Body, double[] ML, double[] MR, List<double> Heads, bool Justified = true);

    internal static double R(double x) => Math.Round(x * 2) / 2;
    internal static double Mode(IEnumerable<double> xs, double fallback) =>
        xs.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).DefaultIfEmpty(fallback).First();
}
