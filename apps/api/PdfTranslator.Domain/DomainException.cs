namespace PdfTranslator.Domain;

/// <summary>Operação que viola uma regra do domínio (ex.: pausar uma tradução já concluída).</summary>
public class DomainException(string message, Exception? inner = null) : Exception(message, inner);
