using PdfTranslator.Application.Abstractions;
using SkiaSharp;

namespace PdfTranslator.Infrastructure.Storage;

/// <summary>Uma pasta por tradução: {root}/{id}/original.pdf e traduzido.pdf.</summary>
public class DiskTranslationFiles(string root) : ITranslationFiles
{
    // 480px de largura: nítido no cartão (até ~20rem) em tela de alta densidade, e uns 40 KB.
    const int CoverWidth = 480;
    const int CoverJpegQuality = 80;

    public async Task SaveOriginalAsync(Guid translationId, Stream content, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder(translationId));
        await using var file = File.Create(OriginalPath(translationId));
        await content.CopyToAsync(file, ct);
    }

    public Task SaveTranslatedAsync(Guid translationId, byte[] content, CancellationToken ct) =>
        File.WriteAllBytesAsync(TranslatedPath(translationId), content, ct);

    public string OriginalPath(Guid translationId) => Path.Combine(Folder(translationId), "original.pdf");

    public Stream OpenTranslated(Guid translationId) => File.OpenRead(TranslatedPath(translationId));

    public Stream OpenCover(Guid translationId)
    {
        var coverPath = Path.Combine(Folder(translationId), "capa.jpg");
        if (!File.Exists(coverPath))
        {
            // Grava num temporário e renomeia: dois pedidos simultâneos não deixam um JPEG pela metade.
            var temporaryPath = $"{coverPath}.{Guid.NewGuid():N}.tmp";
            var originalPdf = File.ReadAllBytes(OriginalPath(translationId));
            File.WriteAllBytes(temporaryPath, RenderCover(originalPdf));
            File.Move(temporaryPath, coverPath, overwrite: true);
        }

        return File.OpenRead(coverPath);
    }

#pragma warning disable CA1416 // PDFtoImage roda em Windows e Linux, que é onde a API roda
    internal static byte[] RenderCover(byte[] pdf)
    {
        using var bitmap = PDFtoImage.Conversion.ToImage(pdf, 0, options: new(Width: CoverWidth, WithAspectRatio: true));
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, CoverJpegQuality);
        return jpeg.ToArray();
    }
#pragma warning restore CA1416

    public void Delete(Guid translationId)
    {
        var folder = Folder(translationId);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Nomes de arquivo da versão original: as pastas já existentes em /dados usam estes.
    string TranslatedPath(Guid translationId) => Path.Combine(Folder(translationId), "traduzido.pdf");

    string Folder(Guid translationId) => Path.Combine(root, translationId.ToString());
}
