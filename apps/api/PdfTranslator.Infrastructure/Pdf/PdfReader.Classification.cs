using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Decide o tipo de cada bloco de texto (título, nota, legenda, lista...) a partir de tamanho de fonte, margens e posição.
public partial class PdfReader
{
    // "Figura 2-1." sim; "Figure 2-3 shows" não.
    static readonly Regex CaptionStart = new(
        @"^(Figura|Fig\.|Figure|Tabela|Table|Quadro|Gráfico)\s*\d+([.\-–]\d+)*\s*[.:–—]",
        RegexOptions.IgnoreCase);

    const string FootnoteMarkers = "*†‡¹²³";
    const double MonoCharWidth = .55; // largura de um caractere mono, em múltiplos do tamanho da fonte

    // A regra: a primeira condição que casar decide o elemento. Ordem importa (nota antes de legenda antes de título...).
    internal static Element Classify(PdfBlock block, BodyStats stats, List<(double Top, double Bottom)> imageVerticalRanges)
    {
        int parity = block.Page % 2;
        double marginLeft = stats.MarginLeft[parity];
        double marginRight = stats.MarginRight[parity];
        double bodyWidth = Math.Max(marginRight - marginLeft, 1);
        double gapLeft = block.Left - marginLeft;
        double gapRight = marginRight - block.Right;
        var text = block.Text;
        var firstLine = block.Lines[0];

        Element Styled(ElementType type, Alignment alignment = Alignment.Justify) =>
            StyledElement(block, type, alignment);

        if (block.Lines.All(line => line.Mono))
        {
            return CodeElement(block);
        }

        var alignment = DetectAlignment(block, marginLeft, marginRight, bodyWidth);
        var headingAlignment = alignment == Alignment.Justify ? Alignment.Left : alignment;
        var bodyAlignment = stats.Justified ? Alignment.Justify : Alignment.Left; // texto corrido segue o livro

        if (block.Size < stats.Body * .9 && LooksLikeFootnote(block, text))
        {
            return Styled(ElementType.Footnote, bodyAlignment);
        }

        if (IsCaption(block, stats, text, alignment, imageVerticalRanges))
        {
            return Styled(ElementType.Caption, Alignment.Center);
        }

        if (block.Lines.Count <= 3 && block.Size > stats.Body * 1.15)
        {
            return Styled(HeadingLevel(block.Size, stats.HeadingSizes), headingAlignment);
        }

        if (block.Lines.Count <= 3 && block.AllBold && text.Length < 150 && !text.EndsWith('.'))
        {
            return Styled(ElementType.Heading3, headingAlignment);
        }

        if (firstLine.HasBullet || (gapLeft < .1 * bodyWidth && Bullet.IsMatch(text)))
        {
            return Styled(ElementType.ListItem, Alignment.Left);
        }

        // Bloco inteiro que é um link (ex.: entrada do sumário): mantém alinhamento sem cair em Quote ou ListItem.
        if (block.LineLink != null)
        {
            return Styled(ElementType.Paragraph, headingAlignment);
        }

        if (IsGlossaryEntry(block, text))
        {
            return GlossaryElement(firstLine.BoldTerm, text);
        }

        // Lista sem marcador no texto (o marcador é desenho vetorial não detectado): bloco recuado com a maioria das linhas curtas.
        bool mostLinesAreShort = block.Lines.Count(line => line.Right - line.Left < .6 * bodyWidth) * 2 >= block.Lines.Count;
        if (alignment == Alignment.Justify && gapLeft > .03 * bodyWidth && block.Lines.Count >= 2 && mostLinesAreShort)
        {
            return UnmarkedListElement(block);
        }

        if (alignment == Alignment.Justify && gapLeft > .05 * bodyWidth && gapRight > .05 * bodyWidth)
        {
            return Styled(ElementType.Quote, bodyAlignment);
        }

        return Styled(ElementType.Paragraph, alignment == Alignment.Justify ? bodyAlignment : alignment);
    }

    /// <summary>Linhas de largura diferente distinguem texto centralizado/à direita de um bloco recuado e justificado.</summary>
    static Alignment DetectAlignment(PdfBlock block, double marginLeft, double marginRight, double bodyWidth)
    {
        var lineLefts = block.Lines.Select(line => line.Left).ToList();
        bool isRagged = block.Lines.Count == 1 || lineLefts.Max() - lineLefts.Min() > 3;
        if (!isRagged)
        {
            return Alignment.Justify;
        }

        double gapLeft = block.Left - marginLeft;
        double gapRight = marginRight - block.Right;

        bool allLinesCentered = block.Lines.All(line =>
            Math.Abs((line.Left - marginLeft) - (marginRight - line.Right)) < .03 * bodyWidth);
        if (gapLeft > .08 * bodyWidth && gapRight > .08 * bodyWidth && allLinesCentered)
        {
            return Alignment.Center;
        }

        bool allLinesTouchRightMargin = block.Lines.All(line => marginRight - line.Right < .02 * bodyWidth);
        if (gapLeft > .2 * bodyWidth && allLinesTouchRightMargin)
        {
            return Alignment.Right;
        }

        return Alignment.Justify;
    }

    /// <summary>Texto pequeno perto da base da página, ou que começa com número ou marcador de nota.</summary>
    static bool LooksLikeFootnote(PdfBlock block, string text) =>
        block.Bottom < block.PageHeight * .2 || char.IsDigit(text[0]) || FootnoteMarkers.Contains(text[0]);

    static bool IsCaption(PdfBlock block, BodyStats stats, string text, Alignment alignment, List<(double Top, double Bottom)> imageVerticalRanges)
    {
        if (block.Size > stats.Body + .5 || block.Lines.Count > 4)
        {
            return false;
        }

        if (CaptionStart.IsMatch(text))
        {
            return true;
        }

        bool isNearImage = imageVerticalRanges.Any(image =>
            (image.Bottom - block.Top) is > -5 and < 30 || (block.Bottom - image.Top) is > -5 and < 30);
        return isNearImage && (block.Size < stats.Body * .95 || alignment == Alignment.Center);
    }

    /// <summary>Heading1 para o maior tamanho de título, Heading2 para o seguinte, Heading3 para os demais.</summary>
    static ElementType HeadingLevel(double size, List<double> headingSizes)
    {
        int largerSizes = headingSizes.Count(headingSize => headingSize > size + .25);
        return largerSizes switch
        {
            0 => ElementType.Heading1,
            1 => ElementType.Heading2,
            _ => ElementType.Heading3,
        };
    }

    static bool IsGlossaryEntry(PdfBlock block, string text)
    {
        var firstLine = block.Lines[0];
        var term = firstLine.BoldTerm;
        bool hasInlineLinks = block.Lines.Any(line => line.Words?.Any(word => word.Link != null) == true);

        return term.Length > 0
            && !char.IsLower(term[0])
            && !firstLine.AllBold
            && text.StartsWith(term)
            && !hasInlineLinks;
    }

    static Element StyledElement(PdfBlock block, ElementType type, Alignment alignment)
    {
        bool isHeading = type is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3;
        bool effectiveBold = block.AllBold || isHeading;
        bool effectiveItalic = block.AllItalic || type is ElementType.Quote or ElementType.Caption;
        var blockLink = block.LineLink;

        var (formattedText, hasMarkup, inlineLinks) = BuildFormattedText(block.Lines, effectiveBold, effectiveItalic, blockLink);
        return new Element(
            type,
            formattedText,
            Alignment: alignment,
            Bold: block.AllBold,
            Italic: block.AllItalic,
            HasMarkup: hasMarkup,
            Link: blockLink,
            InlineLinks: inlineLinks);
    }

    /// <summary>Código: preserva quebras e indentação (recuo convertido em espaços).</summary>
    static Element CodeElement(PdfBlock block)
    {
        var codeLines = block.Lines.Select(line =>
        {
            int indentChars = (int)Math.Round((line.Left - block.Left) / (line.Size * MonoCharWidth));
            return new string(' ', indentChars) + line.Text;
        });
        return new Element(ElementType.Code, string.Join("\n", codeLines), Alignment: Alignment.Left);
    }

    /// <summary>
    /// Normaliza para "termo: definição"; o Render põe em negrito até o primeiro ": ".
    /// shortcut: se o tradutor tirar o ": ", o termo sai sem negrito. Trocar por um campo Term separado se acontecer com frequência.
    /// </summary>
    static Element GlossaryElement(string term, string text)
    {
        var definition = text[term.Length..].TrimStart(':', '—', '–', '-', '.', ' ');
        var normalizedTerm = term.TrimEnd(':', '.', ',', ' ');
        return new Element(ElementType.GlossaryEntry, $"{normalizedTerm}: {definition}", Alignment: Alignment.Left);
    }

    /// <summary>Linha que começa com maiúscula/dígito abre item; as demais continuam o item anterior.</summary>
    static Element UnmarkedListElement(PdfBlock block)
    {
        var builder = new StringBuilder();
        foreach (var line in block.Lines)
        {
            if (builder.Length > 0)
            {
                bool opensNewItem = char.IsUpper(line.Text[0]) || char.IsDigit(line.Text[0]);
                if (opensNewItem)
                {
                    builder.Append('\n');
                }
                else if (builder[^1] != '-')
                {
                    builder.Append(' ');
                }
            }

            builder.Append(line.Text);
        }

        return new Element(ElementType.ListItem, builder.ToString(), Alignment: Alignment.Left);
    }
}
