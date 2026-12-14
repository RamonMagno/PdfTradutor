using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Tests;

public class TranslationTests
{
    const string Portuguese = "Portuguese";

    [Fact]
    public void Allowed_lifecycle()
    {
        var translation = new Translation("usuario-a", "a.pdf", "en");

        translation.Start();
        translation.Pause();
        translation.Resume();
        translation.Start();
        translation.Complete();

        Assert.Equal(TranslationStatus.Completed, translation.Status);
    }

    [Fact]
    public void Invalid_transitions_are_rejected()
    {
        var translation = new Translation("usuario-a", "a.pdf", "en");
        Assert.Throws<DomainException>(translation.Resume);   // Queued não retoma
        Assert.Throws<DomainException>(translation.Complete); // nem conclui sem iniciar

        translation.Start();
        translation.Complete();
        Assert.Throws<DomainException>(translation.Pause);    // concluída não pausa
    }

    [Fact]
    public void Only_queued_translation_can_be_prioritized_and_pause_drops_priority()
    {
        var translation = new Translation("usuario-a", "a.pdf", "en");
        translation.Prioritize();
        Assert.NotNull(translation.PrioritizedAt);
        Assert.Equal(TranslationStatus.Queued, translation.Status);

        translation.Pause();
        Assert.Null(translation.PrioritizedAt);
        Assert.Throws<DomainException>(translation.Prioritize);

        translation.Resume();
        translation.Start();
        Assert.Throws<DomainException>(translation.Prioritize);
    }

    [Fact]
    public void Status_names_round_trip()
    {
        foreach (var status in Enum.GetValues<TranslationStatus>())
        {
            Assert.Equal(status, StatusNames.Parse(StatusNames.Of(status)));
        }

        Assert.Equal("NaFila", StatusNames.Of(TranslationStatus.Queued));
    }

    [Fact]
    public void Cursor_round_trip_and_invalid_input()
    {
        var translation = new Translation("usuario-a", "a.pdf", "en");
        var cursor = TranslationCursor.From(translation);

        Assert.Equal(cursor, TranslationCursor.Parse(cursor.ToString()));
        Assert.Null(TranslationCursor.Parse("x_y"));
        Assert.Null(TranslationCursor.Parse("1"));
        Assert.Null(TranslationCursor.Parse("-1_" + Guid.Empty));
    }

    [Fact]
    public void Segment_is_valid_only_for_its_original()
    {
        var segment = new Segment(Guid.NewGuid(), 0, 0, "Olá", "Hello");

        Assert.True(segment.Matches("Hello"));
        Assert.False(segment.Matches("Goodbye")); // o leitor mudou e o bloco nessa posição é outro: traduz de novo
    }

    /// <summary>Responde com uma função (prompt, número da chamada) e guarda os prompts e o histórico recebidos.</summary>
    class FakeModel(Func<string, int, string> reply) : IAiClient
    {
        public List<string> Prompts { get; } = [];
        public List<IReadOnlyList<(string User, string Assistant)>?> Histories { get; } = [];

        public Task<string> CompleteAsync(
            string prompt,
            int maxTokens,
            CancellationToken ct,
            IReadOnlyList<(string User, string Assistant)>? history = null)
        {
            Prompts.Add(prompt);
            Histories.Add(history);
            return Task.FromResult(reply(prompt, Prompts.Count));
        }
    }

    /// <summary>O texto a traduzir, sem a instrução que vem antes da linha em branco.</summary>
    static string TextOf(string prompt) => prompt[(prompt.IndexOf("\n\n") + 2)..];

    /// <summary>A segunda palavra do texto do prompt (onde os testes põem a URL ou o marcador).</summary>
    static string SecondWordOf(string prompt) => TextOf(prompt).Split(' ')[1];

    [Fact]
    public async Task Segment_prompt_protects_urls_and_cleans_reply()
    {
        // O modelo põe preâmbulo e aspas, mas devolve o marcador: a URL volta intacta.
        var model = new FakeModel((prompt, _) => $"Here is the translation:\n\"Veja {SecondWordOf(prompt)} hoje\"");
        var translated = await TranslationProcessor.TranslateSegmentAsync(
            model, "See https://x.org/a. today", Portuguese, ("Before.", "Antes."), default);

        Assert.Equal("Veja https://x.org/a. hoje", translated);
        Assert.Equal(
            "Translate the following segment into Portuguese, without additional explanation.\n\nSee ⟦1⟧. today",
            model.Prompts[0]); // só o texto
        Assert.Equal("Antes.", model.Histories[0]![0].Assistant); // contexto como turno anterior
        Assert.EndsWith("Before.", model.Histories[0]![0].User);

        // Marcador some duas vezes: a 3ª tentativa vai sem proteção (e sem contexto desde a 2ª).
        model = new FakeModel((prompt, callNumber) => callNumber < 3 ? "Veja hoje" : $"Veja {SecondWordOf(prompt)} hoje");
        translated = await TranslationProcessor.TranslateSegmentAsync(
            model, "See https://x.org/a. today", Portuguese, ("a", "b"), default);

        Assert.Equal("Veja https://x.org/a. hoje", translated);
        Assert.Equal(3, model.Prompts.Count);
        Assert.Null(model.Histories[1]);

        // Resposta curta demais tenta de novo uma vez.
        model = new FakeModel((_, callNumber) =>
            callNumber == 1 ? "Oi" : "Uma frase longa o bastante para passar na verificação de tamanho.");
        await TranslationProcessor.TranslateSegmentAsync(
            model, "A sentence long enough to be checked by the length rule.", Portuguese, null, default);

        Assert.Equal(2, model.Prompts.Count);

        // Modelo repetiu o contexto antes da tradução (linhas a mais): tenta de novo sem contexto.
        model = new FakeModel((_, callNumber) =>
            callNumber == 1 ? "Trecho anterior:\nENCAMINHAR\n\nTexto:\nOlá mundo." : "Olá mundo.");
        translated = await TranslationProcessor.TranslateSegmentAsync(
            model, "Hello world.", Portuguese, ("FORWARD", "ENCAMINHAR"), default);

        Assert.Equal("Olá mundo.", translated);
        Assert.Null(model.Histories[1]);
    }

    [Fact]
    public async Task Table_cells_go_numbered_and_fall_back_cell_by_cell()
    {
        // Célula sem letras ("42") não vai; as outras voltam pela numeração.
        var model = new FakeModel((prompt, _) => string.Join("\n", prompt
            .Split('\n')
            .Where(line => line.Contains("| "))
            .Select(line => line.ToUpperInvariant())));
        var table = await TranslationProcessor.TranslateTableAsync(model, "Name\n42\nSee https://x.org now", Portuguese, default);

        Assert.Equal("NAME\n42\nSEE https://x.org NOW", table);
        Assert.Single(model.Prompts);
        Assert.DoesNotContain("42", model.Prompts[0]);

        // Resposta sem a numeração: cada célula vai sozinha.
        model = new FakeModel((prompt, _) => prompt.Contains("| ") ? "bagunça" : "célula");
        table = await TranslationProcessor.TranslateTableAsync(model, "a cell\n\nother", Portuguese, default);

        Assert.Equal("célula\n\ncélula", table);
        Assert.Equal(3, model.Prompts.Count);
    }

    [Fact]
    public void Language_reply()
    {
        Assert.Equal("English", TranslationProcessor.LanguageName("The language is English."));
        Assert.Equal("Portuguese", TranslationProcessor.LanguageName("Portuguese (Brazil)"));
    }

    [Fact]
    public async Task Inline_markup_protects_links_and_falls_back_when_model_breaks_asterisks()
    {
        // URL âncora [https://...](lnk:1) é protegida inteira; texto âncora [docs](lnk:2) protege só lnk:2.
        var (masked, protectedValues) = TranslationProcessor.Protect("Invite: [https://bit.ly/x](lnk:1) and [the docs](lnk:2)");
        Assert.Equal("Invite: ⟦1⟧ and [the docs](⟦2⟧)", masked);
        Assert.Equal(
            "Convite: [https://bit.ly/x](lnk:1) e [os docs](lnk:2)",
            TranslationProcessor.Restore("Convite: ⟦1⟧ e [os docs](⟦2⟧)", protectedValues));

        // Modelo mantém **negrito** válido -> aceita na 1ª tentativa.
        var keepsMarkup = new FakeModel((_, _) => "Use **10 segundos** aqui.");
        var translated = await TranslationProcessor.TranslateSegmentAsync(
            keepsMarkup, "Use **10 seconds** here.", Portuguese, null, default, hasMarkup: true);

        Assert.Equal("Use **10 segundos** aqui.", translated);
        Assert.Single(keepsMarkup.Prompts);

        // Modelo devolve ** desbalanceado nas 2 primeiras tentativas -> 3ª tentativa vai sem marcação inline.
        var breaksMarkup = new FakeModel((_, callNumber) => callNumber <= 2 ? "Use **10 segundos aqui." : "Use 10 segundos aqui.");
        var fallback = await TranslationProcessor.TranslateSegmentAsync(
            breaksMarkup, "Use **10 seconds** here.", Portuguese, null, default, hasMarkup: true);

        Assert.Equal("Use 10 segundos aqui.", fallback);
        Assert.Equal(3, breaksMarkup.Prompts.Count);
        Assert.DoesNotContain("**", breaksMarkup.Prompts[2]);
    }
}
