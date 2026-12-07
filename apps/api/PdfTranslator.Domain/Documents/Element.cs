namespace PdfTranslator.Domain.Documents;

public enum ElementType { Heading1, Heading2, Heading3, Paragraph, Quote, ListItem, GlossaryEntry, Footnote, Caption, Code, Image, Table }

public enum Alignment { Left, Center, Right, Justify }

/// <summary>Posição no PDF original, em pontos, com origem embaixo à esquerda (como no PdfPig).</summary>
public record Box(double Top, double Bottom, double Left, double Right)
{
    public double Width => Right - Left;
    public double Height => Top - Bottom;
    public Box Union(Box o) => new(Math.Max(Top, o.Top), Math.Min(Bottom, o.Bottom), Math.Min(Left, o.Left), Math.Max(Right, o.Right));
    public bool OverlapsHorizontally(Box o) => Math.Min(Right, o.Right) > Math.Max(Left, o.Left);
}

/// <summary>
/// Um elemento de livro lido do PDF (título, parágrafo, imagem...). Uma página é uma List&lt;Element&gt;
/// em ordem de leitura. Text é mutável porque a tradução substitui o original no lugar.
/// Box e FontSize servem para o PdfWriter reproduzir a página.
/// Table: Text = uma célula por linha, em ordem de linha da tabela (vazias inclusive); Columns = larguras das colunas no
/// original; HeaderRow = primeira linha em negrito. Serif = o original usa fonte com serifa.
/// LineHeight = entrelinha do original em múltiplos do tamanho da fonte (0 = padrão). ParagraphGap = espaço vazio, em pontos,
/// entre os blocos juntados num lote (parágrafos, itens de lista), medido no original (0 = não medido).
/// </summary>
public record Element(ElementType Type, string Text, byte[]? Image = null, double Width = 0, Alignment Alignment = Alignment.Justify,
    Box? Box = null, double FontSize = 0, double[]? Columns = null, bool HeaderRow = false, bool Serif = false,
    double LineHeight = 0, double ParagraphGap = 0)
{
    public string Text { get; set; } = Text;

    // O que vai para o tradutor. O processamento e o download parcial filtram pelo mesmo critério,
    // senão os índices (página, bloco) dos trechos salvos não batem.
    public bool IsTranslatable => Type is not (ElementType.Image or ElementType.Code);
}

/// <summary>Uma página do original: tamanho, margens laterais do corpo do texto e elementos em ordem de leitura.</summary>
public record DocumentPage(double Width, double Height, double MarginLeft, double MarginRight, List<Element> Elements);
