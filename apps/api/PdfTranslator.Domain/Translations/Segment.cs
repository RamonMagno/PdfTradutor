using System.Security.Cryptography;
using System.Text;

namespace PdfTranslator.Domain.Translations;

/// <summary>
/// Um bloco de texto já traduzido, identificado por (página, índice do bloco traduzível na página).
/// É o que permite retomar uma tradução de onde parou. SourceHash = hash do texto original: se o leitor de PDF mudar
/// e o bloco nessa posição for outro, o trecho deixa de valer e é traduzido de novo (null = trecho antigo, sem hash).
/// </summary>
public class Segment
{
    public Guid TranslationId { get; private set; }
    public int Page { get; private set; }
    public int Index { get; private set; }
    public string Text { get; private set; } = "";
    public string? SourceHash { get; private set; }

    private Segment() { } // EF

    public Segment(Guid translationId, int page, int index, string text, string source)
    {
        TranslationId = translationId;
        Page = page;
        Index = index;
        Text = text;
        SourceHash = Hash(source);
    }

    /// <summary>O trecho salvo é a tradução deste texto original?</summary>
    public bool Matches(string source) => SourceHash == null || SourceHash == Hash(source);

    public static string Hash(string source)
    {
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return Convert.ToHexString(hashBytes)[..16];
    }
}
