using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfTranslator.Domain.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokens;

namespace PdfTranslator.Infrastructure.Pdf;

// Anexa a árvore de bookmarks (/Outlines) via atualização incremental PDF (§7.5.6) sobre os bytes do QuestPDF:
// não reserializa nenhuma página/imagem/fonte e preserva 100% dos links internos (SectionLink) e externos (Hyperlink).
public partial class PdfWriter
{
    sealed class OutlineEntry(int objectNumber, int parentObjectNumber, string title, IndirectReference pageReference)
    {
        public int ObjectNumber { get; } = objectNumber;
        public int ParentObjectNumber { get; } = parentObjectNumber;
        public string Title { get; } = title;
        public IndirectReference PageReference { get; } = pageReference;
        public int? PreviousObjectNumber { get; set; }
        public int? NextObjectNumber { get; set; }
        public List<OutlineEntry> Children { get; } = [];
    }

    /// <param name="firstOutputPage">Para cada página do original, a primeira página correspondente no PDF gerado.</param>
    static byte[] AttachBookmarks(byte[] pdfBytes, List<DocumentBookmark> bookmarks, int[] firstOutputPage)
    {
        using var source = PdfDocument.Open(pdfBytes);
        var pageReferences = CollectPageReferences(source);
        if (pageReferences.Count == 0)
        {
            return pdfBytes;
        }

        var trailer = source.Structure.Trailer;
        var rootReference = trailer.Root;
        var catalogDictionary = source.Structure.Catalog.CatalogDictionary;

        long? previousXrefOffset = FindPreviousXrefOffset(pdfBytes);
        if (previousXrefOffset == null)
        {
            return pdfBytes;
        }

        // Monta a árvore de nós filtrando páginas válidas.
        var allEntries = new List<OutlineEntry>();
        int nextObjectNumber = Math.Max(trailer.Size, 1);
        int outlinesRootObjectNumber = nextObjectNumber++;

        List<OutlineEntry> BuildEntries(List<DocumentBookmark> nodes, int parentObjectNumber)
        {
            var siblings = new List<OutlineEntry>();
            foreach (var bookmark in nodes)
            {
                if (bookmark.Page < 1 || bookmark.Page > firstOutputPage.Length)
                {
                    continue;
                }

                int destinationPage = Math.Clamp(firstOutputPage[bookmark.Page - 1], 1, pageReferences.Count);
                int objectNumber = nextObjectNumber++;
                var entry = new OutlineEntry(objectNumber, parentObjectNumber, bookmark.Title, pageReferences[destinationPage - 1]);
                allEntries.Add(entry);
                entry.Children.AddRange(BuildEntries(bookmark.Children, objectNumber));
                siblings.Add(entry);
            }

            for (int index = 0; index < siblings.Count; index++)
            {
                if (index > 0)
                {
                    siblings[index].PreviousObjectNumber = siblings[index - 1].ObjectNumber;
                }

                if (index + 1 < siblings.Count)
                {
                    siblings[index].NextObjectNumber = siblings[index + 1].ObjectNumber;
                }
            }

            return siblings;
        }

        var topEntries = BuildEntries(bookmarks, outlinesRootObjectNumber);
        if (topEntries.Count == 0)
        {
            return pdfBytes;
        }

        using var output = new MemoryStream(pdfBytes.Length + allEntries.Count * 200 + 512);
        output.Write(pdfBytes);
        if (pdfBytes.Length > 0 && pdfBytes[^1] != '\n')
        {
            output.WriteByte((byte)'\n');
        }

        var objectOffsets = new Dictionary<int, long>();

        void WriteAscii(string text) => output.Write(Encoding.ASCII.GetBytes(text));

        // 1) Objeto raiz /Outlines
        objectOffsets[outlinesRootObjectNumber] = output.Position;
        WriteAscii($"{outlinesRootObjectNumber} 0 obj\n"
            + $"<< /Type /Outlines /First {topEntries[0].ObjectNumber} 0 R /Last {topEntries[^1].ObjectNumber} 0 R"
            + $" /Count {CountEntries(topEntries)} >>\nendobj\n");

        // 2) Cada nó de bookmark (título em UTF-16BE com BOM para acentos/Unicode completo)
        foreach (var entry in allEntries)
        {
            objectOffsets[entry.ObjectNumber] = output.Position;
            WriteAscii(SerializeOutlineEntry(entry));
        }

        // 3) Catálogo atualizado apontando para /Outlines, preservando todas as entradas originais (/Pages, /Names, /Dests...)
        objectOffsets[(int)rootReference.ObjectNumber] = output.Position;
        var catalog = new StringBuilder();
        catalog.Append($"{rootReference.ObjectNumber} {rootReference.Generation} obj\n<<");
        foreach (var catalogEntry in catalogDictionary.Data)
        {
            if (catalogEntry.Key == "Outlines")
            {
                continue;
            }

            catalog.Append($" /{catalogEntry.Key} {SerializePdfToken(catalogEntry.Value)}");
        }
        catalog.Append($" /Outlines {outlinesRootObjectNumber} 0 R >>\nendobj\n");
        WriteAscii(catalog.ToString());

        // 4) Tabela xref incremental e trailer apontando para a anterior (/Prev)
        long xrefOffset = output.Position;
        WriteAscii(BuildXrefTable(objectOffsets));

        var newTrailer = new StringBuilder();
        newTrailer.Append($"trailer\n<< /Size {nextObjectNumber} /Root {rootReference.ObjectNumber} {rootReference.Generation} R");
        newTrailer.Append($" /Prev {previousXrefOffset}");
        if (trailer.Info is IndirectReferenceToken infoReference)
        {
            newTrailer.Append($" /Info {infoReference.Data.ObjectNumber} {infoReference.Data.Generation} R");
        }
        newTrailer.Append($" >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        WriteAscii(newTrailer.ToString());

        return output.ToArray();
    }

    /// <summary>Offset do xref atual, lido no "startxref" do fim do arquivo. Null se não encontrar.</summary>
    static long? FindPreviousXrefOffset(byte[] pdfBytes)
    {
        int tailStart = Math.Max(0, pdfBytes.Length - 1024);
        var tail = Encoding.ASCII.GetString(pdfBytes, tailStart, pdfBytes.Length - tailStart);
        var startXrefMatch = Regex.Match(tail, @"startxref\s+(\d+)\s+%%EOF", RegexOptions.RightToLeft);
        if (!startXrefMatch.Success)
        {
            return null;
        }

        return long.Parse(startXrefMatch.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    static int CountEntries(List<OutlineEntry> entries) => entries.Sum(entry => 1 + CountEntries(entry.Children));

    static string SerializeOutlineEntry(OutlineEntry entry)
    {
        var builder = new StringBuilder();
        builder.Append($"{entry.ObjectNumber} 0 obj\n<< /Title {PdfUnicodeHex(entry.Title)} /Parent {entry.ParentObjectNumber} 0 R");

        if (entry.PreviousObjectNumber != null)
        {
            builder.Append($" /Prev {entry.PreviousObjectNumber} 0 R");
        }

        if (entry.NextObjectNumber != null)
        {
            builder.Append($" /Next {entry.NextObjectNumber} 0 R");
        }

        if (entry.Children.Count > 0)
        {
            builder.Append($" /First {entry.Children[0].ObjectNumber} 0 R /Last {entry.Children[^1].ObjectNumber} 0 R");
            builder.Append($" /Count {CountEntries(entry.Children)}");
        }

        builder.Append($" /Dest [{entry.PageReference.ObjectNumber} {entry.PageReference.Generation} R /Fit] >>\nendobj\n");
        return builder.ToString();
    }

    /// <summary>Tabela xref com subseções de objetos de números contíguos, em ordem.</summary>
    static string BuildXrefTable(Dictionary<int, long> objectOffsets)
    {
        var builder = new StringBuilder("xref\n");
        var ordered = objectOffsets.OrderBy(entry => entry.Key).ToList();

        int sectionStart = 0;
        while (sectionStart < ordered.Count)
        {
            int sectionEnd = sectionStart;
            while (sectionEnd + 1 < ordered.Count && ordered[sectionEnd + 1].Key == ordered[sectionEnd].Key + 1)
            {
                sectionEnd++;
            }

            builder.Append($"{ordered[sectionStart].Key} {sectionEnd - sectionStart + 1}\n");
            for (int index = sectionStart; index <= sectionEnd; index++)
            {
                builder.Append($"{ordered[index].Value:D10} 00000 n \n");
            }

            sectionStart = sectionEnd + 1;
        }

        return builder.ToString();
    }

    static List<IndirectReference> CollectPageReferences(PdfDocument document)
    {
        var pageReferences = new List<IndirectReference>();
        var scanner = document.Structure.TokenScanner;

        void Walk(IndirectReference nodeReference)
        {
            if (!DirectObjectFinder.TryGet(new IndirectReferenceToken(nodeReference), scanner, out DictionaryToken? node))
            {
                return;
            }

            if (node.TryGet(NameToken.Type, out NameToken nodeType) && nodeType.Equals(NameToken.Page))
            {
                pageReferences.Add(nodeReference);
                return;
            }

            if (node.TryGet(NameToken.Kids, scanner, out ArrayToken? kids))
            {
                foreach (var kid in kids.Data.OfType<IndirectReferenceToken>())
                {
                    Walk(kid.Data);
                }
            }
        }

        if (document.Structure.Catalog.CatalogDictionary.TryGet(NameToken.Pages, out IndirectReferenceToken pagesReference))
        {
            Walk(pagesReference.Data);
        }

        return pageReferences;
    }

    static string PdfUnicodeHex(string text)
    {
        var bytes = Encoding.BigEndianUnicode.GetBytes(text);
        var builder = new StringBuilder(bytes.Length * 2 + 6);
        builder.Append("<FEFF");
        foreach (var value in bytes)
        {
            builder.Append(value.ToString("X2"));
        }
        builder.Append('>');
        return builder.ToString();
    }

    static string SerializePdfToken(IToken token) => token switch
    {
        IndirectReferenceToken reference => $"{reference.Data.ObjectNumber} {reference.Data.Generation} R",
        NameToken name => $"/{name.Data}",
        NumericToken number => number.Data.ToString(CultureInfo.InvariantCulture),
        BooleanToken boolean => boolean.Data ? "true" : "false",
        NullToken => "null",
        StringToken text => PdfUnicodeHex(text.Data),
        HexToken hex => $"<{Convert.ToHexString(hex.Bytes.ToArray())}>",
        ArrayToken array => $"[{string.Join(" ", array.Data.Select(SerializePdfToken))}]",
        DictionaryToken dictionary => $"<< {string.Join(" ", dictionary.Data.Select(entry => $"/{entry.Key} {SerializePdfToken(entry.Value)}"))} >>",
        _ => "null",
    };
}
