using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PdfTranslator.Api.Endpoints;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Ai;
using PdfTranslator.Application.Translations;

namespace PdfTranslator.Api;

/// <summary>
/// Autenticação em dois caminhos: o front (mesma origem) entra pelo Keycloak via OIDC e fica com um cookie (padrão BFF,
/// o token nunca chega ao JS); apps de outro domínio mandam `Authorization: Bearer` com um JWT do mesmo provedor.
/// </summary>
public static class AuthSetup
{
    public const string ExternalAppsCorsPolicy = "AppsExternos";
    public const string SubjectClaim = "sub";
    public const string CsrfHeader = "X-CSRF";

    const string CookieOrBearerScheme = "CookieOuBearer";
    const string BearerPrefix = "Bearer ";

    public static IServiceCollection AddPdfTranslatorAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var authority = configuration["Auth:Authority"]
            ?? throw new InvalidOperationException("Defina Auth__Authority (URL do realm no provedor de identidade).");
        var requireHttpsMetadata = authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddAuthentication(CookieOrBearerScheme)
            .AddPolicyScheme(CookieOrBearerScheme, "Cookie ou Bearer", options =>
            {
                options.ForwardDefaultSelector = context => HasBearerToken(context.Request)
                    ? JwtBearerDefaults.AuthenticationScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options => ConfigureCookie(options))
            .AddOpenIdConnect(options => ConfigureOpenIdConnect(options, configuration, authority, requireHttpsMetadata))
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.Audience = configuration["Auth:Audience"];
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = requireHttpsMetadata;
            });

        services.AddAuthorization();
        services.AddCors(options => options.AddPolicy(ExternalAppsCorsPolicy, policy => policy
            .WithOrigins(ExternalOrigins(configuration))
            .AllowAnyHeader()
            .AllowAnyMethod()));

        return services;
    }

    /// <summary>
    /// Padrão BFF: o cabeçalho X-CSRF obriga o navegador a fazer preflight de CORS, que barra outras origens.
    /// Bearer não precisa, porque o navegador não manda o token sozinho. Os formulários do Keycloak que passam
    /// pelo proxy (IdentityProviderProxy) ficam de fora: o Keycloak tem a proteção dele.
    /// </summary>
    public static void UseCsrfHeaderCheck(this IApplicationBuilder app, IConfiguration configuration)
    {
        var proxiedPaths = IdentityProviderProxy.PublicPaths(configuration);
        app.Use(async (context, next) =>
        {
            if (!IdentityProviderProxy.IsProxied(context.Request, proxiedPaths) && IsMissingCsrfHeader(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync($"Falta o cabeçalho {CsrfHeader}: 1.");
                return;
            }
            await next(context);
        });
    }

    internal static bool IsMissingCsrfHeader(HttpContext context)
    {
        var request = context.Request;
        var isReadOnly = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        if (isReadOnly || HasBearerToken(request) || context.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }
        return request.Headers[CsrfHeader] != "1";
    }

    static bool HasBearerToken(HttpRequest request) =>
        request.Headers.Authorization.ToString().StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);

    static string[] ExternalOrigins(IConfiguration configuration) =>
        (configuration["Cors:Origens"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.HttpOnly = true;
        // o front chama a API com fetch, que não pode seguir um redirect para a tela de login do provedor
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    static void ConfigureOpenIdConnect(
        OpenIdConnectOptions options,
        IConfiguration configuration,
        string authority,
        bool requireHttpsMetadata)
    {
        options.Authority = authority;
        options.ClientId = configuration["Auth:ClientId"];
        options.ClientSecret = configuration["Auth:ClientSecret"];
        options.RequireHttpsMetadata = requireHttpsMetadata;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.UsePkce = true;
        // form_post exige cookies SameSite=None + Secure, que não funcionam em http://localhost; a volta por GET aceita Lax
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.MapInboundClaims = false;
        options.SaveTokens = true; // o id_token vira id_token_hint no logout
        options.Scope.Add("email");
        options.Events.OnTicketReceived = AdoptOrphansAsync;
        options.Events.OnRedirectToIdentityProviderForSignOut = ReturnSignOutUrlAsync;
        options.Events.OnSignedOutCallbackRedirect = RedirectAfterSignOut;
    }

    // shortcut: o primeiro usuário que entra fica com os dados de antes do login; remover quando não houver instalação antiga.
    static async Task AdoptOrphansAsync(TicketReceivedContext context)
    {
        // o HttpContext.User ainda não foi preenchido aqui: o sub vem do ticket
        var ownerId = context.Principal?.FindFirst(SubjectClaim)?.Value;
        if (string.IsNullOrEmpty(ownerId))
        {
            return;
        }
        var services = context.HttpContext.RequestServices;
        var ct = context.HttpContext.RequestAborted;
        await services.GetRequiredService<TranslationService>().AdoptOrphansAsync(ownerId, ct);
        await services.GetRequiredService<AiSettingsService>().AdoptOrphansAsync(ownerId, ct);
    }

    /// <summary>
    /// O logout é um POST por fetch, que não pode seguir o redirect para o provedor: devolve a URL de saída
    /// para o front navegar até ela. A volta (signout-callback-oidc) vem sem `state`: ver RedirectAfterSignOut.
    /// </summary>
    static async Task ReturnSignOutUrlAsync(RedirectContext context)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        await context.Response.WriteAsJsonAsync(new { url = context.ProtocolMessage.CreateLogoutRequestUrl() });
        context.HandleResponse();
    }

    /// <summary>
    /// Sem `state` o handler só responde 200 vazio na volta do provedor (página em branco): manda para o front,
    /// que pede o login de novo. Só caminho local, como no /auth/login.
    /// </summary>
    static Task RedirectAfterSignOut(RemoteSignOutContext context)
    {
        context.Response.Redirect(AuthEndpoints.LocalUrlOrHome(context.Properties?.RedirectUri));
        context.HandleResponse();
        return Task.CompletedTask;
    }
}
