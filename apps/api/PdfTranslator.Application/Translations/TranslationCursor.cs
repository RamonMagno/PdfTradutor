using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>Posição na listagem paginada (keyset): data de criação + id como desempate. Formato texto: "{ticks}_{guid}".</summary>
public record TranslationCursor(DateTime CreatedAt, Guid Id)
{
    public static TranslationCursor From(Translation translation) => new(translation.CreatedAt, translation.Id);

    public override string ToString() => $"{CreatedAt.Ticks}_{Id}";

    public static TranslationCursor? Parse(string text)
    {
        if (text.Split('_') is not [var ticksText, var idText])
        {
            return null;
        }

        bool hasValidTicks = long.TryParse(ticksText, out var ticks) && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks;
        if (!hasValidTicks || !Guid.TryParse(idText, out var id))
        {
            return null;
        }

        return new(new DateTime(ticks, DateTimeKind.Utc), id);
    }
}
