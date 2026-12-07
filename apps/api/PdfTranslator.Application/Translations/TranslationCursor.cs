using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Application.Translations;

/// <summary>Posição na listagem paginada (keyset): data de criação + id como desempate. Formato texto: "{ticks}_{guid}".</summary>
public record TranslationCursor(DateTime CreatedAt, Guid Id)
{
    public static TranslationCursor From(Translation t) => new(t.CreatedAt, t.Id);

    public override string ToString() => $"{CreatedAt.Ticks}_{Id}";

    public static TranslationCursor? Parse(string s) =>
        s.Split('_') is [var a, var b] && long.TryParse(a, out var ticks) && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks && Guid.TryParse(b, out var id)
            ? new(new DateTime(ticks, DateTimeKind.Utc), id) : null;
}
