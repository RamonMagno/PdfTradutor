using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Application.Abstractions;

public interface IPdfReader
{
    /// <summary>
    /// Lê cada página como lista de elementos em ordem de leitura.
    /// Determinístico: o mesmo PDF gera sempre os mesmos elementos, o que permite retomar pelo índice (página, bloco).
    /// </summary>
    List<DocumentPage> Read(string path);
}
