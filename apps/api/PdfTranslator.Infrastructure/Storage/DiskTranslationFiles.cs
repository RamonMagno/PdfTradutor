using PdfTranslator.Application.Abstractions;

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

    public void Delete(Guid translationId)
    {
        if (Directory.Exists(Folder(translationId))) Directory.Delete(Folder(translationId), recursive: true);
    }

    // Nomes de arquivo da versão original: as pastas já existentes em /dados usam estes.
    string TranslatedPath(Guid translationId) => Path.Combine(Folder(translationId), "traduzido.pdf");
    string Folder(Guid translationId) => Path.Combine(root, translationId.ToString());
}
