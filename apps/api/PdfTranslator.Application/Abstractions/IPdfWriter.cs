using PdfTranslator.Domain.Documents;

namespace PdfTranslator.Application.Abstractions;

public interface IPdfWriter
{
    byte[] Write(DocumentContent document);
}
