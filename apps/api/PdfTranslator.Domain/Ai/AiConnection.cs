namespace PdfTranslator.Domain.Ai;

/// <summary>Uma conexão com um provedor de IA: onde fica (URL) e como autenticar (chave).</summary>
public class AiConnection
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    /// <summary>O `sub` do dono. "" = sem dono (instalação antiga).</summary>
    public string OwnerId { get; private set; } = "";
    public string Name { get; private set; } = "";
    public AiProvider Provider { get; private set; }
    public string? BaseUrl { get; private set; }
    /// <summary>Chave já protegida (criptografada) pela Application; o domínio nunca vê o texto puro.</summary>
    public string? ProtectedApiKey { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    private AiConnection() { } // EF

    public AiConnection(string ownerId, string name, AiProvider provider, string? baseUrl, string? protectedApiKey)
    {
        OwnerId = ownerId;
        Provider = provider;
        Update(name, baseUrl);
        SetApiKey(protectedApiKey);
    }

    public string EffectiveBaseUrl => BaseUrl ?? AiProviders.DefaultBaseUrl(Provider)!;

    public void Update(string name, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Informe um nome para a conexão.");
        }

        string? normalizedUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.Trim().TrimEnd('/');

        if (normalizedUrl == null && AiProviders.DefaultBaseUrl(Provider) == null)
        {
            throw new DomainException($"O provedor {Provider} exige a URL da API.");
        }

        if (normalizedUrl != null && !IsHttpUrl(normalizedUrl))
        {
            throw new DomainException("A URL da API deve começar com http:// ou https://.");
        }

        Name = name.Trim();
        BaseUrl = normalizedUrl;
    }

    static bool IsHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    public void SetApiKey(string? protectedApiKey)
    {
        if (protectedApiKey == null && AiProviders.RequiresApiKey(Provider))
        {
            throw new DomainException($"O provedor {Provider} exige uma chave de API.");
        }

        ProtectedApiKey = protectedApiKey;
    }
}
