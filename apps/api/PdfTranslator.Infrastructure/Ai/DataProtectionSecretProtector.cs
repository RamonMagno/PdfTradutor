using Microsoft.AspNetCore.DataProtection;
using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>Criptografa as chaves de API com o Data Protection do ASP.NET (chaves mestras em {Dados}/.chaves).</summary>
public class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    readonly IDataProtector protector = provider.CreateProtector("PdfTranslator.AiConnection.ApiKey");

    public string Protect(string plaintext) => protector.Protect(plaintext);
    public string Unprotect(string protectedText) => protector.Unprotect(protectedText);
}
