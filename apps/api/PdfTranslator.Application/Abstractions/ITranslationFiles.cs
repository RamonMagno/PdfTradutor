namespace PdfTranslator.Application.Abstractions;

/// <summary>Onde ficam o PDF original e o traduzido de cada tradução.</summary>
public interface ITranslationFiles
{
    Task SaveOriginalAsync(Guid translationId, Stream content, CancellationToken ct = default);
    Task SaveTranslatedAsync(Guid translationId, byte[] content, CancellationToken ct = default);
    string OriginalPath(Guid translationId);
    Stream OpenTranslated(Guid translationId);
    /// <summary>JPEG da primeira página do original, gerado na primeira vez e guardado ao lado dele.</summary>
    Stream OpenCover(Guid translationId);
    void Delete(Guid translationId);
}
