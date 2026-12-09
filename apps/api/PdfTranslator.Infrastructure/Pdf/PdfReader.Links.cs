using System.Text;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Outline.Destinations;
using UglyToad.PdfPig.Tokens;

namespace PdfTranslator.Infrastructure.Pdf;

// Extração de links (internos e externos), bookmarks (outline lateral), marcadores vetoriais e runs inline (negrito/itálico/link).
public partial class PdfReader
{
    const double MinBulletSize = 1.5;
    const double MaxBulletSize = 12;
    const double MaxBulletAspectRatio = 2.5;
    const double NearBlack = .08;

    internal record PageLink(Box Box, ElementLink Link);

    internal record StyledWord(string Text, bool Bold, bool Italic, ElementLink? Link);

    /// <summary>Extrai anotações de link da página (externos URI e internos GoTo/Dest), com cor e sublinhado do original.</summary>
    internal static List<PageLink> ExtractLinks(PdfDocument pdf, Page page, List<Box> horizontalRules)
    {
        var links = new List<PageLink>();
        IReadOnlyList<Annotation> annotations;
        try
        {
            annotations = page.GetAnnotations().ToList();
        }
        catch
        {
            return links;
        }

        foreach (var annotation in annotations)
        {
            if (annotation.Type != AnnotationType.Link)
            {
                continue;
            }

            var linkBox = ToBox(annotation.Rectangle);
            if (linkBox.Width < 1 || linkBox.Height < 1)
            {
                continue;
            }

            var (uri, targetPage) = ResolveLinkTarget(pdf, annotation);
            if (uri == null && targetPage == null)
            {
                continue;
            }

            // Estilo visual: cor das letras e linha horizontal de sublinhado abaixo do texto do link.
            var letters = page.Letters
                .Where(letter => !string.IsNullOrWhiteSpace(letter.Value) && InsideBox(linkBox, letter.BoundingBox))
                .ToList();
            string? color = DetectLinkColor(letters);
            bool underline = DetectUnderline(linkBox, letters, horizontalRules);

            links.Add(new PageLink(linkBox, new ElementLink(uri, targetPage, color, underline)));
        }

        return links;
    }

    static (string? Uri, int? TargetPage) ResolveLinkTarget(PdfDocument pdf, Annotation annotation)
    {
        if (annotation.Action is UriAction uriAction && !string.IsNullOrWhiteSpace(uriAction.Uri))
        {
            return (uriAction.Uri.Trim(), null);
        }

        if (annotation.Action is GoToAction goToAction
            && goToAction.Destination is { PageNumber: >= 1 } destination
            && destination.PageNumber <= pdf.NumberOfPages)
        {
            return (null, destination.PageNumber);
        }

        return (ResolveDictionaryUri(pdf, annotation.AnnotationDictionary), null);
    }

    /// <summary>Fallback para /A &lt;&lt; /S /URI /URI (...) &gt;&gt; quando o PdfPig não materializa UriAction.</summary>
    static string? ResolveDictionaryUri(PdfDocument pdf, DictionaryToken? annotationDictionary)
    {
        if (annotationDictionary == null)
        {
            return null;
        }

        var scanner = pdf.Structure.TokenScanner;
        if (!annotationDictionary.TryGet(NameToken.A, scanner, out DictionaryToken? actionDictionary))
        {
            return null;
        }

        if (actionDictionary.TryGet(NameToken.Uri, scanner, out StringToken? uriString) && !string.IsNullOrWhiteSpace(uriString.Data))
        {
            return uriString.Data.Trim();
        }

        if (actionDictionary.TryGet(NameToken.Uri, scanner, out HexToken? uriHex) && !string.IsNullOrWhiteSpace(uriHex.Data))
        {
            return uriHex.Data.Trim();
        }

        return null;
    }

    static bool InsideBox(Box box, PdfRectangle rectangle)
    {
        var (centerX, centerY) = Center(rectangle);
        return centerX >= box.Left - 1 && centerX <= box.Right + 1 && centerY >= box.Bottom - 1 && centerY <= box.Top + 1;
    }

    /// <summary>Cor mais comum das letras do link, em #RRGGBB. Null se forem todas pretas (cor padrão).</summary>
    static string? DetectLinkColor(List<Letter> letters)
    {
        var countByColor = new Dictionary<string, int>();
        foreach (var letter in letters)
        {
            if (letter.Color == null)
            {
                continue;
            }

            var (red, green, blue) = letter.Color.ToRGBValues();
            if (red < NearBlack && green < NearBlack && blue < NearBlack)
            {
                continue;
            }

            var hex = $"#{ToHexComponent(red)}{ToHexComponent(green)}{ToHexComponent(blue)}";
            countByColor[hex] = countByColor.GetValueOrDefault(hex) + 1;
        }

        return countByColor.Count > 0 ? countByColor.MaxBy(entry => entry.Value).Key : null;
    }

    static string ToHexComponent(double value) => ((int)Math.Round(Math.Clamp(value, 0, 1) * 255)).ToString("X2");

    /// <summary>Há uma linha horizontal logo abaixo da linha de base cobrindo 60%+ da largura do link?</summary>
    static bool DetectUnderline(Box linkBox, List<Letter> letters, List<Box> horizontalRules)
    {
        if (horizontalRules.Count == 0)
        {
            return false;
        }

        bool hasLetters = letters.Count > 0;
        double textLeft = hasLetters ? letters.Min(letter => letter.BoundingBox.Left) : linkBox.Left;
        double textRight = hasLetters ? letters.Max(letter => letter.BoundingBox.Right) : linkBox.Right;
        double baseline = hasLetters
            ? MostFrequent(letters.Select(letter => Math.Round(letter.StartBaseLine.Y, 1)), linkBox.Bottom)
            : linkBox.Bottom;
        double textWidth = Math.Max(textRight - textLeft, 1);

        foreach (var rule in horizontalRules)
        {
            bool isNearBaseline = rule.Top <= baseline + 2.5 && rule.Bottom >= baseline - 6;
            if (!isNearBaseline)
            {
                continue;
            }

            double overlap = Math.Min(rule.Right, textRight + 1) - Math.Max(rule.Left, textLeft - 1);
            if (overlap >= textWidth * 0.6)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Extrai a árvore de bookmarks (outline) do PDF original, mantendo apenas nós que apontam para páginas válidas.</summary>
    internal static List<DocumentBookmark> ExtractBookmarks(PdfDocument pdf)
    {
        if (!pdf.TryGetBookmarks(out var bookmarks) || bookmarks == null)
        {
            return [];
        }

        return ConvertBookmarks(bookmarks.Roots, pdf.NumberOfPages);
    }

    /// <summary>Nó inválido (sem página ou sem título) some, mas os filhos dele sobem um nível.</summary>
    static List<DocumentBookmark> ConvertBookmarks(IReadOnlyList<BookmarkNode> nodes, int pageCount)
    {
        var converted = new List<DocumentBookmark>();
        foreach (var node in nodes)
        {
            var children = ConvertBookmarks(node.Children, pageCount);
            if (node is DocumentBookmarkNode documentNode && IsValidBookmark(documentNode, pageCount))
            {
                converted.Add(new DocumentBookmark(documentNode.Title.Trim(), documentNode.PageNumber, children));
            }
            else if (children.Count > 0)
            {
                converted.AddRange(children);
            }
        }

        return converted;
    }

    static bool IsValidBookmark(DocumentBookmarkNode node, int pageCount) =>
        node.PageNumber >= 1 && node.PageNumber <= pageCount && !string.IsNullOrWhiteSpace(node.Title);

    /// <summary>Pequenas formas vetoriais (círculos/quadrados de 1,5–12pt) fora de tabelas e diagramas usadas como marcadores de lista.</summary>
    internal static List<Box> FindVectorBullets(Page page, List<Box> tables, List<Box> figures)
    {
        var bullets = new List<Box>();
        foreach (var path in page.Paths.Where(path => !path.IsClipping))
        {
            foreach (var subpath in path)
            {
                if (subpath.GetBoundingRectangle() is not { } rectangle)
                {
                    continue;
                }

                var shape = ToBox(rectangle);
                if (!HasBulletSize(shape))
                {
                    continue;
                }

                if (tables.Any(table => Touch(table, shape)) || figures.Any(figure => Touch(figure, shape)))
                {
                    continue;
                }

                bullets.Add(shape);
            }
        }

        return bullets;
    }

    static bool HasBulletSize(Box shape)
    {
        bool sidesInRange = shape.Width >= MinBulletSize && shape.Width <= MaxBulletSize
            && shape.Height >= MinBulletSize && shape.Height <= MaxBulletSize;
        bool isRoughlySquare = Math.Max(shape.Width, shape.Height) <= Math.Min(shape.Width, shape.Height) * MaxBulletAspectRatio;
        return sidesInRange && isRoughlySquare;
    }

    static bool HasVectorBulletLeft(PdfLine line, List<Box> bullets)
    {
        foreach (var bullet in bullets)
        {
            bool isJustLeftOfLine = bullet.Right <= line.Left + 1 && line.Left - bullet.Right <= line.Size * 3.5;
            if (!isJustLeftOfLine)
            {
                continue;
            }

            double bulletCenterY = (bullet.Top + bullet.Bottom) / 2;
            if (bulletCenterY >= line.Bottom - 2 && bulletCenterY <= line.Top + 2)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reconstrói o texto de um bloco com marcação inline (**negrito**, *itálico*, ***ambos*** e [texto](lnk:N)) quando há
    /// variação de estilo ou links inline dentro do bloco. Retorna HasMarkup = false quando todo o bloco tem estilo uniforme.
    /// </summary>
    internal static (string Text, bool HasMarkup, List<ElementLink>? InlineLinks) BuildFormattedText(
        List<PdfLine> lines,
        bool blockBold,
        bool blockItalic,
        ElementLink? blockLink)
    {
        bool NeedsInlineMarkup(StyledWord word) =>
            (word.Bold && !blockBold) || (word.Italic && !blockItalic) || (word.Link != null && word.Link != blockLink);

        bool hasMixedStyle = lines.Any(line => line.Words?.Any(NeedsInlineMarkup) == true);
        if (!hasMixedStyle)
        {
            return (JoinLines(lines.Select(line => line.Text)), false, null);
        }

        var runs = GroupIntoStyleRuns(lines, blockBold, blockItalic, blockLink);

        var builder = new StringBuilder();
        var inlineLinks = new List<ElementLink>();
        foreach (var run in runs)
        {
            var rawText = run.Text.ToString();
            var trimmedText = rawText.Trim();
            if (trimmedText.Length == 0)
            {
                builder.Append(rawText);
                continue;
            }

            int trimmedStart = rawText.IndexOf(trimmedText, StringComparison.Ordinal);
            var leadingSpace = rawText[..trimmedStart];
            var trailingSpace = rawText[(trimmedStart + trimmedText.Length)..];

            string formatted = (run.Bold, run.Italic) switch
            {
                (true, true) => $"***{trimmedText}***",
                (true, false) => $"**{trimmedText}**",
                (false, true) => $"*{trimmedText}*",
                _ => trimmedText,
            };

            if (run.Link != null)
            {
                inlineLinks.Add(run.Link);
                formatted = $"[{formatted}](lnk:{inlineLinks.Count})";
            }

            builder.Append(leadingSpace).Append(formatted).Append(trailingSpace);
        }

        return (builder.ToString().Trim(), true, inlineLinks.Count > 0 ? inlineLinks : null);
    }

    record StyleRun(StringBuilder Text, bool Bold, bool Italic, ElementLink? Link);

    /// <summary>Agrupa palavras contíguas com mesmo estilo (atravessando quebras de linha e juntando palavras hifenizadas).</summary>
    static List<StyleRun> GroupIntoStyleRuns(List<PdfLine> lines, bool blockBold, bool blockItalic, ElementLink? blockLink)
    {
        var runs = new List<StyleRun>();
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var words = lines[lineIndex].Words ?? [];
            for (int wordIndex = 0; wordIndex < words.Count; wordIndex++)
            {
                var word = words[wordIndex];
                bool bold = word.Bold && !blockBold;
                bool italic = word.Italic && !blockItalic;
                var link = word.Link != blockLink ? word.Link : null;
                var lastRun = runs.Count > 0 ? runs[^1] : null;

                bool joinsHyphenatedWord = wordIndex == 0
                    && lineIndex > 0
                    && lastRun != null
                    && lastRun.Text.Length > 0
                    && lastRun.Text[^1] == '-';
                if (joinsHyphenatedWord)
                {
                    lastRun!.Text.Length--;
                }

                bool sameStyle = lastRun != null && lastRun.Bold == bold && lastRun.Italic == italic && lastRun.Link == link;
                if (sameStyle)
                {
                    if (!joinsHyphenatedWord && lastRun!.Text.Length > 0)
                    {
                        lastRun.Text.Append(' ');
                    }

                    lastRun!.Text.Append(word.Text);
                }
                else
                {
                    if (lastRun != null && !joinsHyphenatedWord)
                    {
                        lastRun.Text.Append(' ');
                    }

                    runs.Add(new StyleRun(new StringBuilder(word.Text), bold, italic, link));
                }
            }
        }

        return runs;
    }
}
