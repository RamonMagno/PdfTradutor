namespace PdfTranslator.Domain.Translations;

public enum TranslationStatus
{
    Queued,
    Translating,
    Paused,
    Completed,
    Failed,
}
