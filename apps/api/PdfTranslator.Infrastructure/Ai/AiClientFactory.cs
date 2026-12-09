using Anthropic;
using Microsoft.Extensions.Logging;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>Escolhe o cliente pelo padrão de API da conexão. Provedor novo: um case aqui + uma classe IAiClient.</summary>
public class AiClientFactory(IHttpClientFactory httpClientFactory, ILoggerFactory loggerFactory) : IAiClientFactory
{
    public const string HttpClientName = "ai";

    static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(5);

    public IAiClient Create(AiProvider provider, string baseUrl, string? apiKey, string modelId) => provider switch
    {
        AiProvider.Anthropic => CreateClaudeClient(baseUrl, apiKey, modelId),
        AiProvider.OpenAi or AiProvider.LmStudio or AiProvider.OpenAiCompatible => CreateOpenAiCompatibleClient(provider, baseUrl, apiKey, modelId),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    static ClaudeClient CreateClaudeClient(string baseUrl, string? apiKey, string modelId)
    {
        var anthropicClient = new AnthropicClient
        {
            ApiKey = apiKey,
            BaseUrl = baseUrl,
            Timeout = RequestTimeout,
        };
        return new ClaudeClient(anthropicClient, modelId);
    }

    OpenAiCompatibleClient CreateOpenAiCompatibleClient(AiProvider provider, string baseUrl, string? apiKey, string modelId) =>
        new(
            httpClientFactory.CreateClient(HttpClientName),
            baseUrl,
            apiKey,
            modelId,
            officialOpenAi: provider == AiProvider.OpenAi,
            loggerFactory.CreateLogger<OpenAiCompatibleClient>());
}
