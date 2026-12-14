namespace PdfTranslator.Domain.Ai;

/// <summary>
/// Um modelo disponível numa conexão (ex.: "claude-opus-5-5" na conexão Claude).
/// O modelo marcado como padrão é o que o worker usa para traduzir as traduções do dono; só um por dono pode ser padrão
/// (garantido pelo AiSettingsService, que desmarca os outros).
/// </summary>
public class AiModel
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    /// <summary>O `sub` do dono; sempre o mesmo da conexão.</summary>
    public string OwnerId { get; private set; } = "";
    public Guid ConnectionId { get; private set; }
    public string Name { get; private set; } = "";
    /// <summary>Identificador do modelo na API do provedor.</summary>
    public string ModelId { get; private set; } = "";
    public bool IsDefault { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    private AiModel() { } // EF

    public AiModel(string ownerId, Guid connectionId, string name, string modelId)
    {
        OwnerId = ownerId;
        ConnectionId = connectionId;
        Update(name, modelId);
    }

    public void Update(string name, string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new DomainException("Informe o identificador do modelo no provedor.");
        }

        ModelId = modelId.Trim();
        Name = string.IsNullOrWhiteSpace(name) ? ModelId : name.Trim();
    }

    public void SetDefault(bool isDefault) => IsDefault = isDefault;
}
