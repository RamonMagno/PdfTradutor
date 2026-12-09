using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>
/// Chat Completions (POST /v1/chat/completions): OpenAI, LM Studio, Ollama, OpenRouter, Groq, vLLM...
/// A OpenAI oficial (<paramref name="officialOpenAi"/>) recusa max_tokens e temperature nos modelos de raciocínio,
/// então para ela vai max_completion_tokens e a temperatura padrão.
/// </summary>
public class OpenAiCompatibleClient(
    HttpClient httpClient,
    string baseUrl,
    string? apiKey,
    string modelId,
    bool officialOpenAi,
    ILogger logger) : IAiClient
{
    const int MaxAttempts = 3;
    const int OfficialOpenAiMinTokens = 4096; // o raciocínio também consome desse limite
    const int MaxErrorBodyLength = 500;

    public async Task<string> CompleteAsync(
        string prompt,
        int maxTokens,
        CancellationToken ct,
        IReadOnlyList<(string User, string Assistant)>? history = null)
    {
        var requestBody = BuildRequestBody(prompt, maxTokens, history);

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await SendAsync(requestBody, ct);
            }
            catch (Exception exception) when (attempt < MaxAttempts && !ct.IsCancellationRequested && IsTransient(exception))
            {
                logger.LogWarning(
                    "Falha ao chamar {Url} ({Msg}), tentativa {N}/{Max}",
                    baseUrl, exception.Message, attempt + 1, MaxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
    }

    JsonObject BuildRequestBody(string prompt, int maxTokens, IReadOnlyList<(string User, string Assistant)>? history)
    {
        var messages = new JsonArray();
        foreach (var (userMessage, assistantMessage) in history ?? [])
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = userMessage });
            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = assistantMessage });
        }
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt });

        var body = new JsonObject
        {
            ["model"] = modelId,
            ["messages"] = messages,
        };

        if (officialOpenAi)
        {
            body["max_completion_tokens"] = Math.Max(maxTokens, OfficialOpenAiMinTokens);
        }
        else
        {
            body["max_tokens"] = maxTokens;
            body["temperature"] = 0.2;
        }

        return body;
    }

    async Task<string> SendAsync(JsonObject requestBody, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/chat/completions")
        {
            Content = JsonContent.Create(requestBody),
        };
        if (apiKey != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var response = await httpClient.SendAsync(request, ct);
        var responseText = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = responseText[..Math.Min(responseText.Length, MaxErrorBodyLength)];
            throw new HttpRequestException(
                $"{(int)response.StatusCode} {response.ReasonPhrase}: {errorBody}",
                inner: null,
                response.StatusCode);
        }

        var firstChoice = JsonNode.Parse(responseText)!["choices"]![0]!;
        var content = firstChoice["message"]?["content"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(content))
        {
            throw new InvalidOperationException($"O modelo devolveu resposta vazia (finish_reason: {firstChoice["finish_reason"]}).");
        }

        return content;
    }

    // Aceita a URL com ou sem o /v1 final (a documentação de cada provedor mostra de um jeito).
    string ApiRoot => baseUrl.EndsWith("/v1") ? baseUrl : baseUrl + "/v1";

    // Erro de configuração (chave inválida, modelo inexistente: 4xx) não melhora tentando de novo; 429 sim.
    static bool IsTransient(Exception exception)
    {
        if (exception is not HttpRequestException { StatusCode: { } statusCode })
        {
            return true;
        }

        int code = (int)statusCode;
        return code == 429 || code >= 500;
    }
}
