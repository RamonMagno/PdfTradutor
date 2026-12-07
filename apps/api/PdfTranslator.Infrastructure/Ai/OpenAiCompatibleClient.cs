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
public class OpenAiCompatibleClient(HttpClient http, string baseUrl, string? apiKey, string modelId, bool officialOpenAi, ILogger log) : IAiClient
{
    public async Task<string> CompleteAsync(string prompt, int maxTokens, CancellationToken ct, IReadOnlyList<(string User, string Assistant)>? history = null)
    {
        var messages = new JsonArray();
        foreach (var (user, assistant) in history ?? [])
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = user });
            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = assistant });
        }
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt });
        var body = new JsonObject { ["model"] = modelId, ["messages"] = messages };
        if (officialOpenAi)
            body["max_completion_tokens"] = Math.Max(maxTokens, 4096); // o raciocínio também consome desse limite
        else
        {
            body["max_tokens"] = maxTokens;
            body["temperature"] = 0.2;
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/chat/completions") { Content = JsonContent.Create(body) };
                if (apiKey != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                using var res = await http.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode} {res.ReasonPhrase}: {text[..Math.Min(text.Length, 500)]}", null, res.StatusCode);
                var choice = JsonNode.Parse(text)!["choices"]![0]!;
                var content = choice["message"]?["content"]?.GetValue<string>()?.Trim();
                if (string.IsNullOrEmpty(content)) throw new InvalidOperationException($"O modelo devolveu resposta vazia (finish_reason: {choice["finish_reason"]}).");
                return content;
            }
            catch (Exception e) when (attempt < 3 && !ct.IsCancellationRequested && IsTransient(e))
            {
                log.LogWarning("Falha ao chamar {Url} ({Msg}), tentativa {N}/3", baseUrl, e.Message, attempt + 1);
                await Task.Delay(2000 * attempt, ct);
            }
        }
    }

    // Aceita a URL com ou sem o /v1 final (a documentação de cada provedor mostra de um jeito).
    string ApiRoot => baseUrl.EndsWith("/v1") ? baseUrl : baseUrl + "/v1";

    // Erro de configuração (chave inválida, modelo inexistente: 4xx) não melhora tentando de novo; 429 sim.
    static bool IsTransient(Exception e) =>
        e is not HttpRequestException { StatusCode: { } s } || (int)s == 429 || (int)s >= 500;
}
