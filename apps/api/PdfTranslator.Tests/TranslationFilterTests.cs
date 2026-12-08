using PdfTranslator.Application;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Tests;

// Busca "inteligente" da listagem: como o texto livre vira palavras e filtros.
public class TranslationFilterTests
{
    [Fact]
    public void Parse_SplitsWordsIgnoringCaseAccentsAndSeparators()
    {
        var f = TranslationFilter.Parse("  Tradução System-Design_interview.PDF  system ", null, null);
        Assert.Equal(["traducao", "system", "design", "interview", "pdf"], f.Terms.Select(t => t.Text));
        Assert.All(f.Terms, t => Assert.Null(t.TargetLanguage));
    }

    [Fact]
    public void Parse_RecognizesLanguageWords()
    {
        var f = TranslationFilter.Parse("Inglês pt", null, null);
        Assert.Equal(new SearchTerm("ingles", "English", "en"), f.Terms[0]);
        Assert.Equal(new SearchTerm("pt", "Portuguese", "pt"), f.Terms[1]);
    }

    [Fact]
    public void Parse_StatusesAndTargetLanguage()
    {
        var f = TranslationFilter.Parse(null, "NaFila, Traduzindo,NaFila", " PT ");
        Assert.Equal([TranslationStatus.Queued, TranslationStatus.Translating], f.Statuses);
        Assert.Equal("pt", f.TargetLanguage);
        Assert.Empty(f.Terms);

        Assert.Throws<InvalidInputException>(() => TranslationFilter.Parse(null, "Feito", null));
        Assert.Throws<InvalidInputException>(() => TranslationFilter.Parse(null, null, "fr"));
    }
}
