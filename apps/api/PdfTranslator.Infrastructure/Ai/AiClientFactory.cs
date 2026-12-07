using Anthropic;
using Microsoft.Extensions.Logging;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>Escolhe o cliente pelo padrão de API da conexão. Provedor novo: um case aqui + uma classe IAiClient.</summary>
public class AiClientFactory(IHttpClientFactory http, ILoggerFactory logs) : IAiClientFactory
{
    public const string HttpClientName = "ai";

    public IAiClient Create(AiProvider provider, string baseUrl, string? apiKey, string modelId) => provider switch
    {
        AiProvider.Anthropic => new ClaudeClient(new AnthropicClient { ApiKey = apiKey, BaseUrl = baseUrl, Timeout = TimeSpan.FromMinutes(5) }, modelId),
        AiProvider.OpenAi or AiProvider.LmStudio or AiProvider.OpenAiCompatible =>
            new OpenAiCompatibleClient(http.CreateClient(HttpClientName), baseUrl, apiKey, modelId, provider == AiProvider.OpenAi, logs.CreateLogger<OpenAiCompatibleClient>()),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}
