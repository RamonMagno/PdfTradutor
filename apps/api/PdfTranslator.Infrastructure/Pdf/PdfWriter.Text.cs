using System.Text.RegularExpressions;
using PdfTranslator.Domain.Documents;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PdfTranslator.Infrastructure.Pdf;

// Desenho do texto de cada elemento: fonte, tamanho, alinhamento, listas, glossário, tabelas, notas e marcação inline.
public partial class PdfWriter
{
    const double FootnoteFontSize = 8.5;
    const double CodeFontSize = 8.5;
    const double TableFontSize = 9;

    internal record TextRun(string Text, bool Bold = false, bool Italic = false, ElementLink? Link = null);

    // Família parecida com a do original, só entre as disponíveis: pedir uma que não existe derruba a geração do PDF.
    // Sem serifa fica a padrão do QuestPDF (Lato).
    static readonly string[] SerifFamilies = ["Liberation Serif", "Times New Roman"];
    static readonly string[] MonoFamilies = ["Liberation Mono", "Consolas", "Courier New"];

    static readonly Lazy<HashSet<string>> AvailableFamilies = new(() =>
    {
        var familyNames = FontManager.GetRegisteredFonts().Select(font => font.FamilyName).ToList();
        if (QuestPDF.Settings.UseSystemFonts)
        {
            familyNames.AddRange(FontManager.GetSystemFonts().Select(font => font.FamilyName));
        }

        return new HashSet<string>(familyNames, StringComparer.OrdinalIgnoreCase);
    });

    static readonly Regex InlineLinkPattern = new(@"\[([^\[\]\n]+)\]\(lnk:(\d+)\)");
    static readonly Regex EmphasisPattern = new(
        @"\*\*\*(?=\S)(.+?)(?<=\S)\*\*\*|\*\*(?=\S)(.+?)(?<=\S)\*\*|(?<!\*)\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\*)",
        RegexOptions.Singleline);
    static readonly Regex ParagraphBreak = new(@"\n\s*\n");

    internal static string? Family(Element element, ISet<string> available)
    {
        string[] candidates = element.Type == ElementType.Code ? MonoFamilies
            : element.Serif ? SerifFamilies
            : [];
        return candidates.FirstOrDefault(available.Contains);
    }

    // Família e entrelinha do original para tudo dentro do bloco (texto, itens de lista, células).
    static IContainer Style(IContainer container, Element element)
    {
        var family = Family(element, AvailableFamilies.Value);
        return container.DefaultTextStyle(style =>
        {
            if (element.LineHeight > 0)
            {
                style = style.LineHeight((float)element.LineHeight);
            }

            return family != null ? style.FontFamily(family) : style;
        });
    }

    static float FontSize(Element element, double fallback) => (float)(element.FontSize > 0 ? element.FontSize : fallback);

    // Espaço entre os parágrafos/itens de um lote: o vão medido no original menos a folga da linha (ver Slack).
    static float Spacing(Element element, float fallback) =>
        element.ParagraphGap > 0 ? (float)Math.Max(0, element.ParagraphGap - Slack(element)) : fallback;

    static void RenderFootnotes(IContainer container, List<Element> footnotes, RenderContext context) => container.Column(column =>
    {
        if (footnotes.Count > 0)
        {
            column.Item().PaddingTop(4).Width(120).LineHorizontal(0.5f); // fio separador acima das notas
        }

        foreach (var footnote in footnotes)
        {
            RenderTextBlock(Style(column.Item(), footnote), footnote, FootnoteFontSize, baseBold: false, baseItalic: false, context);
        }
    });

    static void Render(IContainer container, Element element, RenderContext context)
    {
        switch (element.Type)
        {
            case ElementType.Heading1:
                RenderTextBlock(container, element, 22, baseBold: true, baseItalic: false, context);
                break;
            case ElementType.Heading2:
                RenderTextBlock(container, element, 17, baseBold: true, baseItalic: false, context);
                break;
            case ElementType.Heading3:
                RenderTextBlock(container, element, 13, baseBold: true, baseItalic: false, context);
                break;
            case ElementType.Quote:
                RenderTextBlock(container, element, 10.5, baseBold: false, baseItalic: true, context);
                break;
            case ElementType.Caption:
                RenderTextBlock(container, element, 9, baseBold: false, baseItalic: true, context);
                break;
            case ElementType.Code:
                container.Background(Colors.Grey.Lighten4).Padding(4)
                    .Text(element.Text).FontSize(FontSize(element, CodeFontSize)).AlignLeft();
                break;
            case ElementType.ListItem:
                RenderListItems(container, element, context);
                break;
            case ElementType.GlossaryEntry:
                RenderGlossaryEntries(container, element);
                break;
            case ElementType.Table:
                RenderTable(container, element, context);
                break;
            default: // Paragraph e o que mais vier
                RenderTextBlock(container, element, DefaultFontSize, baseBold: false, baseItalic: false, context);
                break;
        }
    }

    /// <summary>Cada linha é um item: marcador original (ou "•") numa coluna fixa de 2em e o texto ao lado.</summary>
    static void RenderListItems(IContainer container, Element element, RenderContext context) => container.Column(column =>
    {
        float fontSize = FontSize(element, DefaultFontSize);
        column.Spacing(Spacing(element, 3));

        foreach (var line in Lines(element.Text))
        {
            var bulletMatch = PdfReader.Bullet.Match(line);
            var bullet = bulletMatch.Success ? bulletMatch.Value.Trim() : "•";
            var itemText = bulletMatch.Success ? line[bulletMatch.Length..] : line;

            column.Item().Row(row =>
            {
                row.ConstantItem(fontSize * 2).Text(bullet).FontSize(fontSize);
                row.RelativeItem().Text(text =>
                    WriteParagraph(text, itemText, element, fontSize, Alignment.Left, baseBold: false, baseItalic: false, context));
            });
        }
    });

    /// <summary>Cada linha "termo: definição", com o termo em negrito.</summary>
    static void RenderGlossaryEntries(IContainer container, Element element) => container.Column(column =>
    {
        column.Spacing(Spacing(element, 4));

        foreach (var line in Lines(element.Text))
        {
            int separatorIndex = line.IndexOf(": ");
            column.Item().Text(text =>
            {
                text.Justify();
                text.DefaultTextStyle(style => style.FontSize(FontSize(element, DefaultFontSize)));

                if (separatorIndex > 0)
                {
                    text.Span(line[..(separatorIndex + 1)]).Bold();
                    text.Span(line[(separatorIndex + 1)..]);
                }
                else
                {
                    text.Span(line);
                }
            });
        }
    });

    /// <summary>Text = uma célula por linha, em ordem de linha; Columns = larguras relativas das colunas.</summary>
    static void RenderTable(IContainer container, Element element, RenderContext context)
    {
        var cells = element.Text.Split('\n');
        var columnWidths = element.Columns!;

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var width in columnWidths)
                {
                    columns.RelativeColumn((float)width);
                }
            });

            for (int cellIndex = 0; cellIndex < cells.Length; cellIndex++)
            {
                var cellText = cells[cellIndex];
                bool isHeaderCell = element.HeaderRow && cellIndex < columnWidths.Length;
                table.Cell().Border(.5f).Padding(3).Text(text =>
                    WriteParagraph(text, cellText, element, FontSize(element, TableFontSize), Alignment.Left, isHeaderCell, baseItalic: false, context));
            }
        });
    }

    // Parágrafos de um lote vêm separados por linha em branco; cada um vira um item de Column com o espaço do original
    // (Spacing) em vez de uma linha vazia inteira. Column e não ParagraphSpacing: este acrescenta mais do que o pedido.
    static void RenderTextBlock(
        IContainer container,
        Element element,
        double fallbackFontSize,
        bool baseBold,
        bool baseItalic,
        RenderContext context) => container.Column(column =>
    {
        float fontSize = FontSize(element, fallbackFontSize);
        column.Spacing(Spacing(element, .4f * fontSize));

        foreach (var paragraph in ParagraphBreak.Split(element.Text))
        {
            column.Item().Text(text =>
                WriteParagraph(text, paragraph, element, fontSize, element.Alignment, baseBold, baseItalic, context));
        }
    });

    static void WriteParagraph(
        TextDescriptor text,
        string paragraph,
        Element element,
        float fontSize,
        Alignment alignment,
        bool baseBold,
        bool baseItalic,
        RenderContext context)
    {
        text.DefaultTextStyle(style => style.FontSize(fontSize));
        ApplyAlignment(text, alignment);

        foreach (var run in ParseInline(paragraph, element.HasMarkup, element.InlineLinks, element.Link))
        {
            if (run.Text.Length == 0)
            {
                continue;
            }

            var span = CreateSpan(text, run, context);

            if (baseBold || element.Bold || run.Bold)
            {
                span.Bold();
            }

            if (baseItalic || element.Italic || run.Italic)
            {
                span.Italic();
            }

            if (run.Link?.Color is { } color)
            {
                span.FontColor(color);
            }

            if (run.Link?.Underline == true)
            {
                span.Underline();
            }
        }
    }

    /// <summary>Link interno para a página traduzida, link externo ou texto simples.</summary>
    static TextSpanDescriptor CreateSpan(TextDescriptor text, TextRun run, RenderContext context)
    {
        if (context.EmitLinks && run.Link?.TargetPage is { } targetPage && targetPage >= 1 && targetPage <= context.ValidPages)
        {
            return text.SectionLink(run.Text, $"page-{targetPage}");
        }

        if (context.EmitLinks && !string.IsNullOrEmpty(run.Link?.Uri))
        {
            return text.Hyperlink(run.Text, run.Link.Uri);
        }

        return text.Span(run.Text);
    }

    /// <summary>Converte marcação inline (**negrito**, *itálico*, ***ambos*** e [texto](lnk:N)) em runs estilizados.
    /// Quando hasMarkup é false, retorna o texto literalmente sem interpretar asteriscos ou colchetes.</summary>
    internal static List<TextRun> ParseInline(string text, bool hasMarkup, List<ElementLink>? inlineLinks, ElementLink? defaultLink = null)
    {
        if (!hasMarkup)
        {
            return [new TextRun(text, Link: defaultLink)];
        }

        var runs = new List<TextRun>();
        int position = 0;
        foreach (Match linkMatch in InlineLinkPattern.Matches(text))
        {
            if (linkMatch.Index > position)
            {
                AppendEmphasisRuns(runs, text[position..linkMatch.Index], defaultLink);
            }

            int linkIndex = int.Parse(linkMatch.Groups[2].Value) - 1;
            bool isKnownLink = inlineLinks != null && linkIndex >= 0 && linkIndex < inlineLinks.Count;
            var link = isKnownLink ? inlineLinks![linkIndex] : defaultLink;
            AppendEmphasisRuns(runs, linkMatch.Groups[1].Value, link);

            position = linkMatch.Index + linkMatch.Length;
        }

        if (position < text.Length)
        {
            AppendEmphasisRuns(runs, text[position..], defaultLink);
        }

        return runs;
    }

    static void AppendEmphasisRuns(List<TextRun> runs, string segment, ElementLink? link)
    {
        int position = 0;
        foreach (Match match in EmphasisPattern.Matches(segment))
        {
            if (match.Index > position)
            {
                runs.Add(new TextRun(segment[position..match.Index], Link: link));
            }

            var boldItalic = match.Groups[1];
            var bold = match.Groups[2];
            var italic = match.Groups[3];

            if (boldItalic.Success)
            {
                runs.Add(new TextRun(boldItalic.Value, Bold: true, Italic: true, Link: link));
            }
            else if (bold.Success)
            {
                runs.Add(new TextRun(bold.Value, Bold: true, Link: link));
            }
            else
            {
                runs.Add(new TextRun(italic.Value, Italic: true, Link: link));
            }

            position = match.Index + match.Length;
        }

        if (position < segment.Length)
        {
            runs.Add(new TextRun(segment[position..], Link: link));
        }
    }

    static void ApplyAlignment(TextDescriptor text, Alignment alignment)
    {
        switch (alignment)
        {
            case Alignment.Center:
                text.AlignCenter();
                break;
            case Alignment.Right:
                text.AlignRight();
                break;
            case Alignment.Left:
                text.AlignLeft();
                break;
            default:
                text.Justify();
                break;
        }
    }

    internal static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
}
