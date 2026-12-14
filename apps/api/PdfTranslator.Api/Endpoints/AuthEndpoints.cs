using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace PdfTranslator.Api.Endpoints;

/// <summary>Entrada e saída do front pelo provedor de identidade (OIDC + cookie). Apps externos usam Bearer e não passam aqui.</summary>
public static class AuthEndpoints
{
    const string HomeUrl = "/";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth");

        auth.MapGet("/login", Login);
        auth.MapPost("/logout", Logout).RequireAuthorization();
        auth.MapGet("/me", Me).RequireAuthorization();
    }

    static IResult Login(string? returnUrl)
    {
        var properties = new AuthenticationProperties { RedirectUri = LocalUrlOrHome(returnUrl) };
        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    /// <summary>Sai do cookie e do provedor; a resposta é `{ url }` da tela de saída do provedor (ver AuthSetup).</summary>
    static IResult Logout() =>
        Results.SignOut(authenticationSchemes: [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);

    static IResult Me(ClaimsPrincipal user)
    {
        var name = user.FindFirst("name")?.Value ?? user.FindFirst("preferred_username")?.Value;
        return Results.Ok(new { nome = name, email = user.FindFirst("email")?.Value });
    }

    /// <summary>Só aceita caminho do próprio site, para o login não virar redirecionamento aberto para outro domínio.</summary>
    internal static string LocalUrlOrHome(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl[0] != '/' || returnUrl.Any(char.IsControl))
        {
            return HomeUrl;
        }
        var isProtocolRelative = returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\');
        if (isProtocolRelative)
        {
            return HomeUrl;
        }
        return returnUrl;
    }
}
