using Anthropic;
using Anthropic.Models.Messages;
using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Infrastructure.Ai;

/// <summary>Claude pela Messages API, usando o SDK oficial (que já faz as novas tentativas em 429/5xx).</summary>
public class ClaudeClient(AnthropicClient client, string modelId) : IAiClient
{
    // Nos modelos atuais o pensamento adaptativo consome do mesmo limite; um limite pequeno (ex.: 10 na
    // detecção de idioma) terminaria antes do texto.
    const int MinMaxTokens = 4096;

    public async Task<string> CompleteAsync(
        string prompt,
        int maxTokens,
        CancellationToken ct,
        IReadOnlyList<(string User, string Assistant)>? history = null)
    {
        var request = new MessageCreateParams
        {
            Model = modelId,
            MaxTokens = Math.Max(maxTokens, MinMaxTokens),
            Messages = BuildMessages(prompt, history),
            // Sem temperature: os modelos atuais recusam com 400.
        };
        var response = await client.Messages.Create(request, ct);

        if (response.StopReason == "refusal")
        {
            throw new InvalidOperationException($"O modelo recusou o trecho ({response.StopDetails?.Category ?? "sem categoria"}).");
        }

        if (response.StopReason == "max_tokens")
        {
            throw new InvalidOperationException("A resposta do modelo foi cortada (max_tokens).");
        }

        var text = string.Concat(response.Content
            .Select(contentBlock => contentBlock.Value)
            .OfType<TextBlock>()
            .Select(textBlock => textBlock.Text))
            .Trim();

        if (text.Length == 0)
        {
            throw new InvalidOperationException($"O modelo devolveu resposta vazia (stop_reason: {response.StopReason}).");
        }

        return text;
    }

    static List<MessageParam> BuildMessages(string prompt, IReadOnlyList<(string User, string Assistant)>? history)
    {
        var messages = new List<MessageParam>();
        foreach (var (userMessage, assistantMessage) in history ?? [])
        {
            messages.Add(new UserMessageParam { Content = userMessage });
            messages.Add(new AssistantMessageParam { Content = assistantMessage });
        }

        messages.Add(new UserMessageParam { Content = prompt });
        return messages;
    }
}
