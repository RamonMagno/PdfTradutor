namespace PdfTranslator.Domain.Translations;

/// <summary>
/// Pedido de tradução de um PDF. Toda mudança de status passa pelos métodos abaixo, que só permitem:
///   Start:    Queued → Translating           (o worker pegou o pedido)
///   Complete: Translating → Completed
///   Pause:    Queued | Translating → Paused   (perde a prioridade)
///   Prioritize: Queued → Queued, à frente da fila (o usuário pediu "Iniciar agora")
///   Resume:   Paused | Failed → Queued
///   Fail:     qualquer → Failed
/// </summary>
public class Translation
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    /// <summary>Quem pediu: o `sub` do usuário no provedor de identidade. "" = dado antigo, ainda sem dono.</summary>
    public string OwnerId { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public string TargetLanguage { get; private set; } = ""; // pt | en | es
    public string? SourceLanguage { get; private set; }
    public TranslationStatus Status { get; private set; } = TranslationStatus.Queued;
    public int TotalPages { get; private set; }
    public int TranslatedPages { get; private set; }
    public string? Error { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;

    /// <summary>Quando o usuário pediu para iniciar antes das outras; a fila atende primeiro o pedido mais recente.</summary>
    public DateTime? PrioritizedAt { get; private set; }

    private Translation() { } // EF

    public Translation(string ownerId, string fileName, string targetLanguage)
    {
        OwnerId = ownerId;
        FileName = fileName;
        TargetLanguage = targetLanguage;
    }

    public void Pause()
    {
        ChangeStatus(TranslationStatus.Paused, TranslationStatus.Queued, TranslationStatus.Translating);
        PrioritizedAt = null;
    }

    public void Prioritize()
    {
        if (Status != TranslationStatus.Queued)
        {
            throw new DomainException("Só dá para iniciar agora uma tradução que está na fila.");
        }

        PrioritizedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Resume() => ChangeStatus(TranslationStatus.Queued, TranslationStatus.Paused, TranslationStatus.Failed);
    public void Start() => ChangeStatus(TranslationStatus.Translating, TranslationStatus.Queued);
    public void Complete() => ChangeStatus(TranslationStatus.Completed, TranslationStatus.Translating);

    public void Fail(string error)
    {
        Status = TranslationStatus.Failed;
        Error = error;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Chamado ao começar (ou retomar) o processamento, quando já se sabe o idioma de origem e o tamanho do PDF.</summary>
    public void PrepareProcessing(string sourceLanguage, int totalPages)
    {
        SourceLanguage = sourceLanguage;
        TotalPages = totalPages;
        Error = null;
    }

    public void SetTranslatedPages(int pages)
    {
        TranslatedPages = pages;
        UpdatedAt = DateTime.UtcNow;
    }

    void ChangeStatus(TranslationStatus newStatus, params TranslationStatus[] allowedFrom)
    {
        if (!allowedFrom.Contains(Status))
        {
            string allowedNames = string.Join(", ", allowedFrom.Select(StatusNames.Of));
            throw new DomainException($"Só é possível ir para {StatusNames.Of(newStatus)} a partir de: {allowedNames}.");
        }

        Status = newStatus;
        UpdatedAt = DateTime.UtcNow;
    }
}
