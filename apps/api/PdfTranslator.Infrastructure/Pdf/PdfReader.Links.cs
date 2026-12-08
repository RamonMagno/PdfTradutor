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
    internal record PageLink(Box Box, ElementLink Link);

    internal record StyledWord(string Text, bool Bold, bool Italic, ElementLink? Link);

    /// <summary>Extrai anotações de link da página (externos URI e internos GoTo/Dest), com cor e sublinhado do original.</summary>
    internal static List<PageLink> ExtractLinks(PdfDocument pdf, Page page, List<Box> hRules)
    {
        var result = new List<PageLink>();
        IReadOnlyList<Annotation> annotations;
        try { annotations = [.. page.GetAnnotations()]; }
        catch { return result; }

        foreach (var a in annotations)
        {
            if (a.Type != AnnotationType.Link) continue;
            var box = ToBox(a.Rectangle);
            if (box.Width < 1 || box.Height < 1) continue;

            string? uri = null;
            int? targetPage = null;

            if (a.Action is UriAction ua && !string.IsNullOrWhiteSpace(ua.Uri))
                uri = ua.Uri.Trim();
            else if (a.Action is GoToAction gta && gta.Destination is { PageNumber: >= 1 } dest && dest.PageNumber <= pdf.NumberOfPages)
                targetPage = dest.PageNumber;
            else
                ResolveDictionaryLink(pdf, a.AnnotationDictionary, out uri, out targetPage);

            if (uri == null && targetPage == null) continue;

            // Estilo visual: cor das letras e linha horizontal de sublinhado abaixo do texto do link.
            var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value) && InsideBox(box, l.BoundingBox)).ToList();
            string? color = DetectLinkColor(letters);
            bool underline = DetectUnderline(box, letters, hRules);

            result.Add(new(box, new(uri, targetPage, color, underline)));
        }
        return result;
    }

    static void ResolveDictionaryLink(PdfDocument pdf, DictionaryToken? dict, out string? uri, out int? targetPage)
    {
        uri = null;
        targetPage = null;
        if (dict == null) return;

        // Fallback para /A << /S /URI /URI (...) >> quando o PdfPig não materializa UriAction.
        if (dict.TryGet(NameToken.A, pdf.Structure.TokenScanner, out DictionaryToken? actionDict))
        {
            if (actionDict.TryGet(NameToken.Uri, pdf.Structure.TokenScanner, out StringToken? uriStr) && !string.IsNullOrWhiteSpace(uriStr.Data))
                uri = uriStr.Data.Trim();
            else if (actionDict.TryGet(NameToken.Uri, pdf.Structure.TokenScanner, out HexToken? uriHex) && !string.IsNullOrWhiteSpace(uriHex.Data))
                uri = uriHex.Data.Trim();
        }
    }

    static bool InsideBox(Box b, PdfRectangle r)
    {
        double cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        return cx >= b.Left - 1 && cx <= b.Right + 1 && cy >= b.Bottom - 1 && cy <= b.Top + 1;
    }

    static string? DetectLinkColor(List<Letter> letters)
    {
        var counts = new Dictionary<string, int>();
        foreach (var l in letters)
        {
            if (l.Color == null) continue;
            var (r, g, b) = l.Color.ToRGBValues();
            if (r < 0.08 && g < 0.08 && b < 0.08) continue; // preto padrão
            var hex = $"#{(int)Math.Round(Math.Clamp(r, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(g, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(b, 0, 1) * 255):X2}";
            counts[hex] = counts.GetValueOrDefault(hex) + 1;
        }
        return counts.Count > 0 ? counts.MaxBy(kv => kv.Value).Key : null;
    }

    static bool DetectUnderline(Box linkBox, List<Letter> letters, List<Box> hRules)
    {
        if (hRules.Count == 0) return false;
        double left = letters.Count > 0 ? letters.Min(l => l.BoundingBox.Left) : linkBox.Left;
        double right = letters.Count > 0 ? letters.Max(l => l.BoundingBox.Right) : linkBox.Right;
        double baseline = letters.Count > 0 ? Mode(letters.Select(l => Math.Round(l.StartBaseLine.Y, 1)), linkBox.Bottom) : linkBox.Bottom;
        double w = Math.Max(right - left, 1);

        foreach (var r in hRules)
        {
            if (r.Top > baseline + 2.5 || r.Bottom < baseline - 6) continue;
            double overlap = Math.Min(r.Right, right + 1) - Math.Max(r.Left, left - 1);
            if (overlap >= w * 0.6) return true;
        }
        return false;
    }

    /// <summary>Extrai a árvore de bookmarks (outline) do PDF original, mantendo apenas nós que apontam para páginas válidas.</summary>
    internal static List<DocumentBookmark> ExtractBookmarks(PdfDocument pdf)
    {
        if (!pdf.TryGetBookmarks(out var bookmarks) || bookmarks == null) return [];
        List<DocumentBookmark> Convert(IReadOnlyList<BookmarkNode> nodes)
        {
            var list = new List<DocumentBookmark>();
            foreach (var n in nodes)
            {
                var children = Convert(n.Children);
                if (n is DocumentBookmarkNode doc && doc.PageNumber >= 1 && doc.PageNumber <= pdf.NumberOfPages && !string.IsNullOrWhiteSpace(doc.Title))
                    list.Add(new(doc.Title.Trim(), doc.PageNumber, children));
                else if (children.Count > 0)
                    list.AddRange(children);
            }
            return list;
        }
        return Convert(bookmarks.Roots);
    }

    /// <summary>Pequenas formas vetoriais (círculos/quadrados de 1,5–12pt) fora de tabelas e diagramas usadas como marcadores de lista.</summary>
    internal static List<Box> FindVectorBullets(Page page, List<Box> tables, List<Box> figures)
    {
        var bullets = new List<Box>();
        foreach (var path in page.Paths.Where(p => !p.IsClipping))
            foreach (var sp in path)
            {
                if (sp.GetBoundingRectangle() is not { } r) continue;
                var b = ToBox(r);
                if (b.Width < 1.5 || b.Width > 12 || b.Height < 1.5 || b.Height > 12) continue;
                if (Math.Max(b.Width, b.Height) > Math.Min(b.Width, b.Height) * 2.5) continue;
                if (tables.Any(t => Touch(t, b)) || figures.Any(f => Touch(f, b))) continue;
                bullets.Add(b);
            }
        return bullets;
    }

    static bool HasVectorBulletLeft(Ln l, List<Box> bullets)
    {
        foreach (var b in bullets)
        {
            if (b.Right > l.Left + 1 || l.Left - b.Right > l.Size * 3.5) continue;
            double cy = (b.Top + b.Bottom) / 2;
            if (cy >= l.Bottom - 2 && cy <= l.Top + 2) return true;
        }
        return false;
    }

    /// <summary>
    /// Reconstrói o texto de um bloco com marcação inline (**negrito**, *itálico*, ***ambos*** e [texto](lnk:N)) quando há
    /// variação de estilo ou links inline dentro do bloco. Retorna HasMarkup = false quando todo o bloco tem estilo uniforme.
    /// </summary>
    internal static (string Text, bool HasMarkup, List<ElementLink>? InlineLinks) BuildFormattedText(
        List<Ln> lines, bool blockBold, bool blockItalic, ElementLink? blockLink)
    {
        if (lines.All(l => l.Words == null || l.Words.Count == 0))
            return (JoinLines(lines.Select(l => l.Text)), false, null);

        // Verifica se alguma palavra realmente precisa de marcador inline (negrito/itálico além do bloco ou link inline).
        bool hasMixed = false;
        foreach (var l in lines)
            foreach (var w in l.Words!)
                if ((w.Bold && !blockBold) || (w.Italic && !blockItalic) || (w.Link != null && w.Link != blockLink))
                {
                    hasMixed = true;
                    break;
                }
        if (!hasMixed) return (JoinLines(lines.Select(l => l.Text)), false, null);

        // Agrupa palavras contíguas com mesmo estilo (atravessando quebras de linha e juntando palavras hifenizadas).
        var runs = new List<(StringBuilder Text, bool Bold, bool Italic, ElementLink? Link)>();
        for (int li = 0; li < lines.Count; li++)
        {
            var ws = lines[li].Words!;
            for (int wi = 0; wi < ws.Count; wi++)
            {
                var w = ws[wi];
                bool bold = w.Bold && !blockBold;
                bool italic = w.Italic && !blockItalic;
                var link = w.Link != blockLink ? w.Link : null;

                bool joinHyphen = wi == 0 && li > 0 && runs.Count > 0 && runs[^1].Text.Length > 0 && runs[^1].Text[^1] == '-';
                if (joinHyphen) runs[^1].Text.Length--;

                if (runs.Count > 0 && runs[^1].Bold == bold && runs[^1].Italic == italic && runs[^1].Link == link)
                {
                    if (!joinHyphen && runs[^1].Text.Length > 0) runs[^1].Text.Append(' ');
                    runs[^1].Text.Append(w.Text);
                }
                else
                {
                    if (runs.Count > 0 && !joinHyphen) runs[^1].Text.Append(' ');
                    runs.Add((new StringBuilder(w.Text), bold, italic, link));
                }
            }
        }

        var sb = new StringBuilder();
        var inlineLinks = new List<ElementLink>();
        foreach (var run in runs)
        {
            var raw = run.Text.ToString();
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) { sb.Append(raw); continue; }

            var leading = raw[..raw.IndexOf(trimmed, StringComparison.Ordinal)];
            var trailing = raw[(raw.IndexOf(trimmed, StringComparison.Ordinal) + trimmed.Length)..];

            string formatted = trimmed;
            if (run.Bold && run.Italic) formatted = $"***{formatted}***";
            else if (run.Bold) formatted = $"**{formatted}**";
            else if (run.Italic) formatted = $"*{formatted}*";

            if (run.Link != null)
            {
                inlineLinks.Add(run.Link);
                formatted = $"[{formatted}](lnk:{inlineLinks.Count})";
            }

            sb.Append(leading).Append(formatted).Append(trailing);
        }

        return (sb.ToString().Trim(), true, inlineLinks.Count > 0 ? inlineLinks : null);
    }
}
