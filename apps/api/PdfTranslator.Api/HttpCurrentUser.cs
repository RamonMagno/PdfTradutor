using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Api;

/// <summary>
/// Lê o `sub` do usuário da requisição só quando alguém pede o Id: a inicialização e o worker resolvem os serviços
/// sem HttpContext, então o construtor não pode exigir usuário.
/// </summary>
public class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string Id =>
        accessor.HttpContext?.User.FindFirst(AuthSetup.SubjectClaim)?.Value
        ?? throw new InvalidOperationException("Requisição sem usuário autenticado: falta RequireAuthorization na rota?");
}
