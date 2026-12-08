using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Application.Abstractions;

public interface IPdfReader
{
    /// <summary>
    /// Lê cada página como lista de elementos em ordem de leitura e os bookmarks (outline) do original.
    /// Determinístico: o mesmo PDF gera sempre os mesmos elementos, o que permite retomar pelo índice (página, bloco).
    /// </summary>
    DocumentContent Read(string path);
}
