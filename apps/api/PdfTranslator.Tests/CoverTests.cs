using PdfTranslator.Infrastructure.Storage;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SkiaSharp;

namespace PdfTranslator.Tests;

// Capa do cartão: JPEG da primeira página do original, gerado uma vez e guardado em {id}/capa.jpg.
public class CoverTests
{
    [Fact]
    public async Task OpenCover_RendersFirstPageOnceAndCachesIt()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(50);
            page.Content().Text("Capa");
        })).GeneratePdf();

        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var files = new DiskTranslationFiles(root);
        var translationId = Guid.NewGuid();
        try
        {
            await files.SaveOriginalAsync(translationId, new MemoryStream(pdf), CancellationToken.None);

            var jpeg = ReadAll(files.OpenCover(translationId));
            using var image = SKBitmap.Decode(jpeg);
            Assert.True(jpeg[0] == 0xFF && jpeg[1] == 0xD8, "deve ser JPEG");
            Assert.Equal(480, image.Width);
            Assert.InRange(image.Height, 670, 690); // A4 mantém a proporção (~1,41)

            var cachedPath = Path.Combine(root, translationId.ToString(), "capa.jpg");
            var firstWriteTime = File.GetLastWriteTimeUtc(cachedPath);
            using (files.OpenCover(translationId))
            {
            }

            Assert.Equal(firstWriteTime, File.GetLastWriteTimeUtc(cachedPath)); // a segunda chamada não gera de novo
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    static byte[] ReadAll(Stream stream)
    {
        using (stream)
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
