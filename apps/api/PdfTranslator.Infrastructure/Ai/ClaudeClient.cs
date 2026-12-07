using Anthropic;
using Anthropic.Models.Messages;
using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>Claude pela Messages API, usando o SDK oficial (que já faz as novas tentativas em 429/5xx).</summary>
public class ClaudeClient(AnthropicClient client, string modelId) : IAiClient
{
    public async Task<string> CompleteAsync(string prompt, int maxTokens, CancellationToken ct, IReadOnlyList<(string User, string Assistant)>? history = null)
    {
        var response = await client.Messages.Create(new MessageCreateParams
        {
            Model = modelId,
            // Nos modelos atuais o pensamento adaptativo consome do mesmo limite; um limite pequeno (ex.: 10 na
            // detecção de idioma) terminaria antes do texto. Sem temperature: os modelos atuais recusam com 400.
            MaxTokens = Math.Max(maxTokens, 4096),
            Messages = [.. (history ?? []).SelectMany(h => new MessageParam[] { new UserMessageParam { Content = h.User }, new AssistantMessageParam { Content = h.Assistant } }),
                new UserMessageParam { Content = prompt }],
        }, ct);

        if (response.StopReason == "refusal")
            throw new InvalidOperationException($"O modelo recusou o trecho ({response.StopDetails?.Category ?? "sem categoria"}).");
        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
        if (response.StopReason == "max_tokens") throw new InvalidOperationException("A resposta do modelo foi cortada (max_tokens).");
        if (text.Length == 0) throw new InvalidOperationException($"O modelo devolveu resposta vazia (stop_reason: {response.StopReason}).");
        return text;
    }
}
