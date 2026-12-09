namespace PdfTranslator.Domain.Ai;

/// <summary>Padrão de API de um provedor de IA. Define qual cliente fala com ele.</summary>
public enum AiProvider
{
    OpenAi,            // api.openai.com
    Anthropic,         // Claude (api.anthropic.com)
    LmStudio,          // servidor local, API compatível com OpenAI
    OpenAiCompatible,  // qualquer outro com API compatível com OpenAI (Ollama, OpenRouter, Groq, vLLM...)
}

public static class AiProviders
{
    /// <summary>URL usada quando a conexão não informa uma. Null = a URL é obrigatória.</summary>
    public static string? DefaultBaseUrl(AiProvider provider) => provider switch
    {
        AiProvider.OpenAi => "https://api.openai.com",
        AiProvider.Anthropic => "https://api.anthropic.com",
        AiProvider.LmStudio => "http://localhost:1234",
        _ => null,
    };

    /// <summary>Provedores na nuvem exigem chave; os locais/compatíveis normalmente não.</summary>
    public static bool RequiresApiKey(AiProvider provider) =>
        provider is AiProvider.OpenAi or AiProvider.Anthropic;
}
