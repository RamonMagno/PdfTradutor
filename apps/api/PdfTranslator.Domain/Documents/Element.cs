namespace PdfTranslator.Domain.Documents;

public enum ElementType
{
    Heading1,
    Heading2,
    Heading3,
    Paragraph,
    Quote,
    ListItem,
    GlossaryEntry,
    Footnote,
    Caption,
    Code,
    Image,
    Table,
}

public enum Alignment
{
    Left,
    Center,
    Right,
    Justify,
}

/// <summary>Posição no PDF original, em pontos, com origem embaixo à esquerda (como no PdfPig).</summary>
public record Box(double Top, double Bottom, double Left, double Right)
{
    public double Width => Right - Left;
    public double Height => Top - Bottom;

    public Box Union(Box other) => new(
        Top: Math.Max(Top, other.Top),
        Bottom: Math.Min(Bottom, other.Bottom),
        Left: Math.Min(Left, other.Left),
        Right: Math.Max(Right, other.Right));

    public bool OverlapsHorizontally(Box other) => Math.Min(Right, other.Right) > Math.Max(Left, other.Left);
}

/// <summary>Destino e aparência de um link extraído do PDF original.</summary>
public record ElementLink(string? Uri = null, int? TargetPage = null, string? Color = null, bool Underline = false);

/// <summary>Entrada da árvore de bookmarks (outline lateral) do PDF original.</summary>
public record DocumentBookmark(string Title, int Page, List<DocumentBookmark> Children)
{
    public string Title { get; set; } = Title;
}

/// <summary>
/// Um elemento de livro lido do PDF (título, parágrafo, imagem...). Uma página é uma List&lt;Element&gt;
/// em ordem de leitura. Text é mutável porque a tradução substitui o original no lugar.
/// Box e FontSize servem para o PdfWriter reproduzir a página.
/// Table: Text = uma célula por linha, em ordem de linha da tabela (vazias inclusive); Columns = larguras das colunas no
/// original; HeaderRow = primeira linha em negrito. Serif = o original usa fonte com serifa.
/// LineHeight = entrelinha do original em múltiplos do tamanho da fonte (0 = padrão). ParagraphGap = espaço vazio, em pontos,
/// entre os blocos juntados num lote (parágrafos, itens de lista), medido no original (0 = não medido).
/// Bold/Italic = bloco inteiro em negrito/itálico. HasMarkup = Text contém marcação inline (**negrito**, *itálico*, [texto](lnk:N)).
/// Link = destino/estilo quando o bloco inteiro é um link; InlineLinks = destinos 1-based referenciados por lnk:N em Text.
/// </summary>
public record Element(
    ElementType Type,
    string Text,
    byte[]? Image = null,
    double Width = 0,
    Alignment Alignment = Alignment.Justify,
    Box? Box = null,
    double FontSize = 0,
    double[]? Columns = null,
    bool HeaderRow = false,
    bool Serif = false,
    double LineHeight = 0,
    double ParagraphGap = 0,
    bool Bold = false,
    bool Italic = false,
    bool HasMarkup = false,
    ElementLink? Link = null,
    List<ElementLink>? InlineLinks = null)
{
    public string Text { get; set; } = Text;
    public bool HasMarkup { get; set; } = HasMarkup;
    public List<ElementLink>? InlineLinks { get; set; } = InlineLinks;

    // O que vai para o tradutor. O processamento e o download parcial filtram pelo mesmo critério,
    // senão os índices (página, bloco) dos trechos salvos não batem.
    public bool IsTranslatable => Type is not (ElementType.Image or ElementType.Code);

    /// <summary>A tradução estragou a marcação inline: o bloco passa a ser texto simples, sem links internos.</summary>
    public void DropInlineMarkup()
    {
        HasMarkup = false;
        InlineLinks = null;
    }
}

/// <summary>Uma página do original: tamanho, margens laterais do corpo do texto, elementos em ordem de leitura e se tinha numeração.</summary>
public record DocumentPage(
    double Width,
    double Height,
    double MarginLeft,
    double MarginRight,
    List<Element> Elements,
    bool HasPageNumber = false);

/// <summary>Conteúdo completo extraído de um PDF: páginas em ordem e árvore de bookmarks (outline) do original.</summary>
public record DocumentContent(List<DocumentPage> Pages, List<DocumentBookmark> Bookmarks);
