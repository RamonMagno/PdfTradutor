namespace PdfTranslator.Application.Abstractions;

/// <summary>Criptografa segredos (chaves de API) antes de irem para o banco.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedText);
}
