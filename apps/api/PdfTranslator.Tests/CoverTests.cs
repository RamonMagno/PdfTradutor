using QuestPDF.Fluent;
using PdfTranslator.Infrastructure.Storage;
using SkiaSharp;

namespace PdfTranslator.Tests;

// Capa do cartão: JPEG da primeira página do original, gerado uma vez e guardado em {id}/capa.jpg.
public class CoverTests
{
    [Fact]
    public async Task OpenCover_RendersFirstPageOnceAndCachesIt()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var pdf = Document.Create(d => d.Page(p => { p.Size(QuestPDF.Helpers.PageSizes.A4); p.Margin(50); p.Content().Text("Capa"); })).GeneratePdf();
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var files = new DiskTranslationFiles(root);
        var id = Guid.NewGuid();
        try
        {
            await files.SaveOriginalAsync(id, new MemoryStream(pdf), CancellationToken.None);

            byte[] first;
            using (var s = files.OpenCover(id)) { using var m = new MemoryStream(); s.CopyTo(m); first = m.ToArray(); }
            using var img = SKBitmap.Decode(first);
            Assert.True(first[0] == 0xFF && first[1] == 0xD8, "deve ser JPEG");
            Assert.Equal(480, img.Width);
            Assert.InRange(img.Height, 670, 690); // A4 mantém a proporção (~1,41)

            var cached = Path.Combine(root, id.ToString(), "capa.jpg");
            var written = File.GetLastWriteTimeUtc(cached);
            using (files.OpenCover(id)) { }
            Assert.Equal(written, File.GetLastWriteTimeUtc(cached)); // a segunda chamada não gera de novo
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
