using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Ai;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Tests;

public class AiSettingsTests
{
    [Fact]
    public void Connection_validates_url_and_key_by_provider()
    {
        Assert.Throws<DomainException>(() => new AiConnection("Claude", AiProvider.Anthropic, null, null));            // exige chave
        Assert.Throws<DomainException>(() => new AiConnection("Ollama", AiProvider.OpenAiCompatible, null, null));     // exige URL
        Assert.Throws<DomainException>(() => new AiConnection("X", AiProvider.LmStudio, "ftp://host", null));
        Assert.Throws<DomainException>(() => new AiConnection(" ", AiProvider.LmStudio, null, null));

        var c = new AiConnection("Ollama", AiProvider.OpenAiCompatible, " http://host:11434/ ", null);
        Assert.Equal("http://host:11434", c.EffectiveBaseUrl);
        Assert.Equal("https://api.anthropic.com", new AiConnection("Claude", AiProvider.Anthropic, null, "k").EffectiveBaseUrl);
    }

    [Fact]
    public async Task Only_one_default_model_and_first_becomes_default()
    {
        var repo = new FakeRepo();
        var s = new AiSettingsService(repo, new FakeProtector(), null!);
        var c = await s.CreateConnectionAsync(new("Claude", AiProvider.Anthropic, null, "sk-secreta"));

        var a = await s.CreateModelAsync(new(c.Id, null, "claude-opus-5-5"));
        Assert.True(a.IsDefault);
        Assert.Equal("claude-opus-5-5", a.Name);
        var b = await s.CreateModelAsync(new(c.Id, "Haiku", "claude-haiku-5-5"));
        Assert.False(b.IsDefault);

        await s.SetDefaultModelAsync(b.Id);
        Assert.Single(repo.Models, m => m.IsDefault);
        Assert.True(repo.Models.Single(m => m.Id == b.Id).IsDefault);
    }

    [Fact]
    public async Task Api_key_is_stored_protected_and_never_returned()
    {
        var repo = new FakeRepo();
        var s = new AiSettingsService(repo, new FakeProtector(), null!);
        var c = await s.CreateConnectionAsync(new("OpenAI", AiProvider.OpenAi, null, "sk-secreta"));
        Assert.True(c.HasApiKey);
        Assert.Equal("enc:sk-secreta", repo.Connections.Single().ProtectedApiKey);

        await s.UpdateConnectionAsync(c.Id, new("OpenAI 2", AiProvider.OpenAi, null, null)); // null mantém a chave
        Assert.Equal("enc:sk-secreta", repo.Connections.Single().ProtectedApiKey);
        await Assert.ThrowsAsync<DomainException>(() => s.UpdateConnectionAsync(c.Id, new("OpenAI", AiProvider.OpenAi, null, ""))); // OpenAI exige chave
        await Assert.ThrowsAsync<InvalidInputException>(() => s.UpdateConnectionAsync(c.Id, new("X", AiProvider.Anthropic, null, null)));
    }

    class FakeProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string Unprotect(string protectedText) => protectedText[4..];
    }

    class FakeRepo : IAiSettingsRepository
    {
        public readonly List<AiConnection> Connections = [];
        public readonly List<AiModel> Models = [];
        public Task<List<AiConnection>> ListConnectionsAsync(CancellationToken ct) => Task.FromResult(Connections.ToList());
        public Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct) => Task.FromResult(Connections.FirstOrDefault(c => c.Id == id));
        public Task<List<AiModel>> ListModelsAsync(CancellationToken ct) => Task.FromResult(Models.ToList());
        public Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct) => Task.FromResult(Models.FirstOrDefault(m => m.Id == id));
        public Task<AiModel?> GetDefaultModelAsync(CancellationToken ct) => Task.FromResult(Models.FirstOrDefault(m => m.IsDefault));
        public void Add(AiConnection connection) => Connections.Add(connection);
        public void Add(AiModel model) => Models.Add(model);
        public void Remove(AiConnection connection) => Connections.Remove(connection);
        public void Remove(AiModel model) => Models.Remove(model);
        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
