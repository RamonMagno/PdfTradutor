using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Application.Abstractions;

/// <summary>Um modelo de IA pronto para receber prompts. Cada provedor tem sua implementação na Infrastructure.</summary>
public interface IAiClient
{
    /// <summary>Envia um prompt de usuário e devolve o texto da resposta.</summary>
    /// <param name="history">Turnos anteriores (pergunta, resposta) enviados antes do prompt, como conversa.</param>
    Task<string> CompleteAsync(string prompt, int maxTokens, CancellationToken ct, IReadOnlyList<(string User, string Assistant)>? history = null);
}

/// <summary>Cria o cliente certo para o padrão de API (provedor) da conexão.</summary>
public interface IAiClientFactory
{
    /// <param name="apiKey">Chave em texto puro (já desprotegida), ou null.</param>
    IAiClient Create(AiProvider provider, string baseUrl, string? apiKey, string modelId);
}
