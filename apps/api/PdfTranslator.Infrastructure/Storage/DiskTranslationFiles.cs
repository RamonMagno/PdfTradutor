using PdfTranslator.Application.Abstractions;
using SkiaSharp;

namespace PdfTranslator.Infrastructure.Storage;

/// <summary>Uma pasta por tradução: {root}/{id}/original.pdf e traduzido.pdf.</summary>
public class DiskTranslationFiles(string root) : ITranslationFiles
{
    public async Task SaveOriginalAsync(Guid translationId, Stream content, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder(translationId));
        await using var f = File.Create(OriginalPath(translationId));
        await content.CopyToAsync(f, ct);
    }

    public Task SaveTranslatedAsync(Guid translationId, byte[] content, CancellationToken ct) =>
        File.WriteAllBytesAsync(TranslatedPath(translationId), content, ct);

    public string OriginalPath(Guid translationId) => Path.Combine(Folder(translationId), "original.pdf");

    public Stream OpenTranslated(Guid translationId) => File.OpenRead(TranslatedPath(translationId));

    public Stream OpenCover(Guid translationId)
    {
        var path = Path.Combine(Folder(translationId), "capa.jpg");
        if (!File.Exists(path))
        {
            // Grava num temporário e renomeia: dois pedidos simultâneos não deixam um JPEG pela metade.
            var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tmp, RenderCover(File.ReadAllBytes(OriginalPath(translationId))));
            File.Move(tmp, path, overwrite: true);
        }
        return File.OpenRead(path);
    }

    // 480px de largura: nítido no cartão (até ~20rem) em tela de alta densidade, e uns 40 KB.
#pragma warning disable CA1416 // PDFtoImage roda em Windows e Linux, que é onde a API roda
    internal static byte[] RenderCover(byte[] pdf)
    {
        using var bmp = PDFtoImage.Conversion.ToImage(pdf, 0, options: new(Width: 480, WithAspectRatio: true));
        using var jpg = bmp.Encode(SKEncodedImageFormat.Jpeg, 80);
        return jpg.ToArray();
    }
#pragma warning restore CA1416

    public void Delete(Guid translationId)
    {
        if (Directory.Exists(Folder(translationId))) Directory.Delete(Folder(translationId), recursive: true);
    }

    // Nomes de arquivo da versão original: as pastas já existentes em /dados usam estes.
    string TranslatedPath(Guid translationId) => Path.Combine(Folder(translationId), "traduzido.pdf");
    string Folder(Guid translationId) => Path.Combine(root, translationId.ToString());
}
