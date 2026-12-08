using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Documents;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Tests;

public class TranslationTests
{
    [Fact]
    public void Allowed_lifecycle()
    {
        var t = new Translation("a.pdf", "en");
        t.Start();
        t.Pause();
        t.Resume();
        t.Start();
        t.Complete();
        Assert.Equal(TranslationStatus.Completed, t.Status);
    }

    [Fact]
    public void Invalid_transitions_are_rejected()
    {
        var t = new Translation("a.pdf", "en");
        Assert.Throws<DomainException>(t.Resume);   // Queued não retoma
        Assert.Throws<DomainException>(t.Complete); // nem conclui sem iniciar
        t.Start();
        t.Complete();
        Assert.Throws<DomainException>(t.Pause);    // concluída não pausa
    }

    [Fact]
    public void Status_names_round_trip()
    {
        foreach (var s in Enum.GetValues<TranslationStatus>())
            Assert.Equal(s, StatusNames.Parse(StatusNames.Of(s)));
        Assert.Equal("NaFila", StatusNames.Of(TranslationStatus.Queued));
    }

    [Fact]
    public void Cursor_round_trip_and_invalid_input()
    {
        var t = new Translation("a.pdf", "en");
        Assert.Equal(TranslationCursor.From(t), TranslationCursor.Parse(TranslationCursor.From(t).ToString()));
        Assert.Null(TranslationCursor.Parse("x_y"));
        Assert.Null(TranslationCursor.Parse("1"));
        Assert.Null(TranslationCursor.Parse("-1_" + Guid.Empty));
    }

    [Fact]
    public void Segment_is_valid_only_for_its_original()
    {
        var s = new Segment(Guid.NewGuid(), 0, 0, "Olá", "Hello");
        Assert.True(s.Matches("Hello"));
        Assert.False(s.Matches("Goodbye")); // o leitor mudou e o bloco nessa posição é outro: traduz de novo
    }

    // Responde com uma função do prompt e guarda os prompts e o histórico recebidos.
    class FakeModel(Func<string, int, string> reply) : IAiClient
    {
        public List<string> Prompts { get; } = [];
        public List<IReadOnlyList<(string User, string Assistant)>?> Histories { get; } = [];
        public Task<string> CompleteAsync(string prompt, int maxTokens, CancellationToken ct, IReadOnlyList<(string User, string Assistant)>? history = null)
        {
            Prompts.Add(prompt);
            Histories.Add(history);
            return Task.FromResult(reply(prompt, Prompts.Count));
        }
    }

    static string TextOf(string prompt) => prompt[(prompt.IndexOf("\n\n") + 2)..];

    [Fact]
    public async Task Segment_prompt_protects_urls_and_cleans_reply()
    {
        // O modelo põe preâmbulo e aspas, mas devolve o marcador: a URL volta intacta.
        var m = new FakeModel((p, _) => $"Here is the translation:\n\"Veja {TextOf(p).Split(' ')[1]} hoje\"");
        var r = await TranslationProcessor.TranslateSegmentAsync(m, "See https://x.org/a. today", "Portuguese", ("Before.", "Antes."), default);
        Assert.Equal("Veja https://x.org/a. hoje", r);
        Assert.Equal("Translate the following segment into Portuguese, without additional explanation.\n\nSee ⟦1⟧. today", m.Prompts[0]); // só o texto
        Assert.Equal("Antes.", m.Histories[0]![0].Assistant); // contexto como turno anterior
        Assert.EndsWith("Before.", m.Histories[0]![0].User);

        // Marcador some duas vezes: a 3ª tentativa vai sem proteção (e sem contexto desde a 2ª).
        m = new FakeModel((p, n) => n < 3 ? "Veja hoje" : $"Veja {TextOf(p).Split(' ')[1]} hoje");
        Assert.Equal("Veja https://x.org/a. hoje", await TranslationProcessor.TranslateSegmentAsync(m, "See https://x.org/a. today", "Portuguese", ("a", "b"), default));
        Assert.Equal(3, m.Prompts.Count);
        Assert.Null(m.Histories[1]);

        // Resposta curta demais tenta de novo uma vez.
        m = new FakeModel((_, n) => n == 1 ? "Oi" : "Uma frase longa o bastante para passar na verificação de tamanho.");
        await TranslationProcessor.TranslateSegmentAsync(m, "A sentence long enough to be checked by the length rule.", "Portuguese", null, default);
        Assert.Equal(2, m.Prompts.Count);

        // Modelo repetiu o contexto antes da tradução (linhas a mais): tenta de novo sem contexto.
        m = new FakeModel((_, n) => n == 1 ? "Trecho anterior:\nENCAMINHAR\n\nTexto:\nOlá mundo." : "Olá mundo.");
        Assert.Equal("Olá mundo.", await TranslationProcessor.TranslateSegmentAsync(m, "Hello world.", "Portuguese", ("FORWARD", "ENCAMINHAR"), default));
        Assert.Null(m.Histories[1]);
    }

    [Fact]
    public async Task Table_cells_go_numbered_and_fall_back_cell_by_cell()
    {
        // Célula sem letras ("42") não vai; as outras voltam pela numeração.
        var m = new FakeModel((p, _) => string.Join("\n", p.Split('\n').Where(l => l.Contains("| ")).Select(l => l.ToUpperInvariant())));
        Assert.Equal("NAME\n42\nSEE https://x.org NOW", await TranslationProcessor.TranslateTableAsync(m, "Name\n42\nSee https://x.org now", "Portuguese", default));
        Assert.Single(m.Prompts);
        Assert.DoesNotContain("42", m.Prompts[0]);

        // Resposta sem a numeração: cada célula vai sozinha.
        m = new FakeModel((p, _) => p.Contains("| ") ? "bagunça" : "célula");
        Assert.Equal("célula\n\ncélula", await TranslationProcessor.TranslateTableAsync(m, "a cell\n\nother", "Portuguese", default));
        Assert.Equal(3, m.Prompts.Count);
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
        var (masked, kept) = TranslationProcessor.Protect("Invite: [https://bit.ly/x](lnk:1) and [the docs](lnk:2)");
        Assert.Equal("Invite: ⟦1⟧ and [the docs](⟦2⟧)", masked);
        Assert.Equal("Convite: [https://bit.ly/x](lnk:1) e [os docs](lnk:2)",
            TranslationProcessor.Restore("Convite: ⟦1⟧ e [os docs](⟦2⟧)", kept));

        // Modelo mantém **negrito** válido -> aceita na 1ª tentativa.
        var ok = new FakeModel((_, _) => "Use **10 segundos** aqui.");
        var res = await TranslationProcessor.TranslateSegmentAsync(ok, "Use **10 seconds** here.", "Portuguese", null, default, hasMarkup: true);
        Assert.Equal("Use **10 segundos** aqui.", res);
        Assert.Single(ok.Prompts);

        // Modelo devolve ** desbalanceado nas 2 primeiras tentativas -> 3ª tentativa vai sem marcação inline.
        var broken = new FakeModel((_, n) => n <= 2 ? "Use **10 segundos aqui." : "Use 10 segundos aqui.");
        var fallback = await TranslationProcessor.TranslateSegmentAsync(broken, "Use **10 seconds** here.", "Portuguese", null, default, hasMarkup: true);
        Assert.Equal("Use 10 segundos aqui.", fallback);
        Assert.Equal(3, broken.Prompts.Count);
        Assert.DoesNotContain("**", broken.Prompts[2]);
    }
}
