using Yarp.ReverseProxy.Configuration;

namespace PdfTranslator.Api;

/// <summary>
/// O Keycloak fica só na rede interna do Docker; o navegador chega à tela de login por esta API (YARP).
/// Passam só as rotas públicas do realm da aplicação e os arquivos do tema: o console de administração
/// (/admin) e o realm master não são repassados.
/// </summary>
public static class IdentityProviderProxy
{
    const string RealmsSegment = "/realms/";
    const string ClusterId = "keycloak";

    public static IServiceCollection AddIdentityProviderProxy(this IServiceCollection services, IConfiguration configuration)
    {
        var routes = PublicPaths(configuration)
            .Select(path => new RouteConfig
            {
                RouteId = $"{ClusterId}{path}",
                ClusterId = ClusterId,
                Match = new RouteMatch { Path = $"{path}/{{**resto}}" },
                // Host original: o Keycloak monta as URLs (descoberta, formulários) com o endereço que o navegador usa
                Transforms = [new Dictionary<string, string> { ["RequestHeaderOriginalHost"] = "true" }],
            })
            .ToList();

        var clusters = new[]
        {
            new ClusterConfig
            {
                ClusterId = ClusterId,
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["interno"] = new() { Address = Authority(configuration).GetLeftPart(UriPartial.Authority) },
                },
            },
        };

        services.AddReverseProxy().LoadFromMemory(routes, clusters);
        return services;
    }

    internal static List<string> PublicPaths(IConfiguration configuration) => PublicPaths(Authority(configuration));

    /// <summary>Caminhos repassados ao Keycloak, tirados de Auth:Authority (ex.: http://keycloak:8080/idp/realms/pdftradutor).</summary>
    internal static List<string> PublicPaths(Uri authority)
    {
        var realmPath = authority.AbsolutePath.TrimEnd('/');
        var realmsIndex = realmPath.IndexOf(RealmsSegment, StringComparison.Ordinal);
        if (realmsIndex < 0)
        {
            throw new InvalidOperationException($"Auth__Authority deve apontar para um realm (…{RealmsSegment}<nome>).");
        }

        var keycloakBasePath = realmPath[..realmsIndex];
        return [realmPath, $"{keycloakBasePath}/resources"];
    }

    /// <summary>True para requisições que vão para o Keycloak: o CSRF delas é problema dele, não da API.</summary>
    internal static bool IsProxied(HttpRequest request, IReadOnlyList<string> publicPaths) =>
        publicPaths.Any(path => request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase));

    static Uri Authority(IConfiguration configuration) =>
        new(configuration["Auth:Authority"] ?? throw new InvalidOperationException("Defina Auth__Authority."));
}
