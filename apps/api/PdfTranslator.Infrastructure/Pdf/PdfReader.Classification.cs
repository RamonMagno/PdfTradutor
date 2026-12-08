using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Infrastructure.Pdf;

// Decide o tipo de cada bloco de texto (título, nota, legenda, lista...) a partir de tamanho de fonte, margens e posição.
public partial class PdfReader
{
    static readonly Regex CaptionStart = new(@"^(Figura|Fig\.|Figure|Tabela|Table|Quadro|Gráfico)\s*\d+([.\-–]\d+)*\s*[.:–—]", RegexOptions.IgnoreCase); // "Figura 2-1." sim; "Figure 2-3 shows" não

    // A regra: a primeira condição que casar decide o elemento. Ordem importa (nota antes de legenda antes de título...).
    internal static Element Classify(Feat f, Stats s, List<(double Top, double Bottom)> imgs)
    {
        double mL = s.ML[f.Page % 2], mR = s.MR[f.Page % 2], w = Math.Max(mR - mL, 1), gapL = f.Left - mL, gapR = mR - f.Right;
        var text = f.Text;
        var blockLink = f.LineLink;
        bool blockBold = f.AllBold, blockItalic = f.AllItalic;

        Element Styled(ElementType k, Alignment a = Alignment.Justify)
        {
            bool effectiveBold = blockBold || k is ElementType.Heading1 or ElementType.Heading2 or ElementType.Heading3;
            bool effectiveItalic = blockItalic || k is ElementType.Quote or ElementType.Caption;
            var (fmt, hasMarkup, inlineLinks) = BuildFormattedText(f.Lines, effectiveBold, effectiveItalic, blockLink);
            return new(k, fmt, null, 0, a, Bold: blockBold, Italic: blockItalic, HasMarkup: hasMarkup, Link: blockLink, InlineLinks: inlineLinks);
        }

        if (f.Lines.All(l => l.Mono)) // preserva quebras e indentação (~0,55em por caractere)
            return new(ElementType.Code, string.Join("\n", f.Lines.Select(l => new string(' ', (int)Math.Round((l.Left - f.Left) / (l.Size * .55))) + l.Text)), null, 0, Alignment.Left);

        // Linhas de largura diferente distinguem texto centralizado/à direita de um bloco recuado e justificado.
        var lefts = f.Lines.Select(l => l.Left).ToList();
        bool ragged = f.Lines.Count == 1 || lefts.Max() - lefts.Min() > 3;
        var align = ragged && gapL > .08 * w && gapR > .08 * w && f.Lines.All(l => Math.Abs((l.Left - mL) - (mR - l.Right)) < .03 * w) ? Alignment.Center
            : ragged && gapL > .2 * w && f.Lines.All(l => mR - l.Right < .02 * w) ? Alignment.Right
            : Alignment.Justify;
        var headAlign = align == Alignment.Justify ? Alignment.Left : align;
        var body = s.Justified ? Alignment.Justify : Alignment.Left; // texto corrido segue o livro: justificado ou à esquerda

        if (f.Size < s.Body * .9 && (f.Bottom < f.PageH * .2 || char.IsDigit(text[0]) || "*†‡¹²³".Contains(text[0])))
            return Styled(ElementType.Footnote, body);
        bool nearImg = imgs.Any(m => (m.Bottom - f.Top) is > -5 and < 30 || (f.Bottom - m.Top) is > -5 and < 30);
        if (f.Size <= s.Body + .5 && f.Lines.Count <= 4 && (CaptionStart.IsMatch(text) || nearImg && (f.Size < s.Body * .95 || align == Alignment.Center)))
            return Styled(ElementType.Caption, Alignment.Center);
        if (f.Lines.Count <= 3 && f.Size > s.Body * 1.15)
            return Styled(Math.Min(s.Heads.Count(h => h > f.Size + .25), 2) switch { 0 => ElementType.Heading1, 1 => ElementType.Heading2, _ => ElementType.Heading3 }, headAlign);
        if (f.Lines.Count <= 3 && blockBold && text.Length < 150 && !text.EndsWith('.'))
            return Styled(ElementType.Heading3, headAlign);
        if (f.Lines[0].HasBullet || gapL < .1 * w && Bullet.IsMatch(text))
            return Styled(ElementType.ListItem, Alignment.Left);
        // Bloco inteiro que é um link (ex.: entrada do sumário): mantém alinhamento sem cair em Quote ou ListItem.
        if (blockLink != null)
            return Styled(ElementType.Paragraph, align == Alignment.Justify ? Alignment.Left : align);
        var term = f.Lines[0].BoldTerm;
        if (term.Length > 0 && !char.IsLower(term[0]) && !f.Lines[0].AllBold && text.StartsWith(term) && !f.Lines.Any(l => l.Words?.Any(wd => wd.Link != null) == true))
        {
            // Normaliza para "termo: definição"; o Render põe em negrito até o primeiro ": ".
            // shortcut: se o tradutor tirar o ": ", o termo sai sem negrito. Trocar por um campo Term separado se acontecer com frequência.
            var rest = text[term.Length..].TrimStart(':', '—', '–', '-', '.', ' ');
            return new(ElementType.GlossaryEntry, $"{term.TrimEnd(':', '.', ',', ' ')}: {rest}", null, 0, Alignment.Left);
        }
        // Lista sem marcador no texto (o marcador é desenho vetorial não detectado): bloco recuado com a maioria das linhas curtas.
        // Linha que começa com maiúscula/dígito abre item; as demais continuam o item anterior.
        if (align == Alignment.Justify && gapL > .03 * w && f.Lines.Count >= 2 && f.Lines.Count(l => l.Right - l.Left < .6 * w) * 2 >= f.Lines.Count)
        {
            var sb = new StringBuilder();
            foreach (var l in f.Lines)
                sb.Append(sb.Length == 0 ? "" : char.IsUpper(l.Text[0]) || char.IsDigit(l.Text[0]) ? "\n" : sb[^1] == '-' ? "" : " ").Append(l.Text);
            return new(ElementType.ListItem, sb.ToString(), null, 0, Alignment.Left);
        }
        if (align == Alignment.Justify && gapL > .05 * w && gapR > .05 * w)
            return Styled(ElementType.Quote, body);
        return Styled(ElementType.Paragraph, align == Alignment.Justify ? body : align);
    }
}
