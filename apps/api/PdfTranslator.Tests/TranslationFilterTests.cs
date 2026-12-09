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
        var filter = TranslationFilter.Parse("  Tradução System-Design_interview.PDF  system ", null, null);

        Assert.Equal(["traducao", "system", "design", "interview", "pdf"], filter.Terms.Select(term => term.Text));
        Assert.All(filter.Terms, term => Assert.Null(term.TargetLanguage));
    }

    [Fact]
    public void Parse_RecognizesLanguageWords()
    {
        var filter = TranslationFilter.Parse("Inglês pt", null, null);

        Assert.Equal(new SearchTerm("ingles", "English", "en"), filter.Terms[0]);
        Assert.Equal(new SearchTerm("pt", "Portuguese", "pt"), filter.Terms[1]);
    }

    [Fact]
    public void Parse_StatusesAndTargetLanguage()
    {
        var filter = TranslationFilter.Parse(null, "NaFila, Traduzindo,NaFila", " PT ");

        Assert.Equal([TranslationStatus.Queued, TranslationStatus.Translating], filter.Statuses);
        Assert.Equal("pt", filter.TargetLanguage);
        Assert.Empty(filter.Terms);

        Assert.Throws<InvalidInputException>(() => TranslationFilter.Parse(null, "Feito", null));
        Assert.Throws<InvalidInputException>(() => TranslationFilter.Parse(null, null, "fr"));
    }
}
