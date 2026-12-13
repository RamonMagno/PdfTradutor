using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Ai;
using PdfTranslator.Domain;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Tests;

public class AiSettingsTests
{
    const string Owner = "usuario-a";
    const string OtherOwner = "usuario-b";

    [Fact]
    public void Connection_validates_url_and_key_by_provider()
    {
        Assert.Throws<DomainException>(() => new AiConnection(Owner, "Claude", AiProvider.Anthropic, null, null));        // exige chave
        Assert.Throws<DomainException>(() => new AiConnection(Owner, "Ollama", AiProvider.OpenAiCompatible, null, null)); // exige URL
        Assert.Throws<DomainException>(() => new AiConnection(Owner, "X", AiProvider.LmStudio, "ftp://host", null));
        Assert.Throws<DomainException>(() => new AiConnection(Owner, " ", AiProvider.LmStudio, null, null));

        var ollama = new AiConnection(Owner, "Ollama", AiProvider.OpenAiCompatible, " http://host:11434/ ", null);
        Assert.Equal("http://host:11434", ollama.EffectiveBaseUrl);

        var claude = new AiConnection(Owner, "Claude", AiProvider.Anthropic, null, "k");
        Assert.Equal("https://api.anthropic.com", claude.EffectiveBaseUrl);
    }

    [Fact]
    public async Task Only_one_default_model_and_first_becomes_default()
    {
        var repository = new FakeRepository();
        var service = CreateService(repository, new FakeCurrentUser(Owner));
        var connection = await service.CreateConnectionAsync(new("Claude", AiProvider.Anthropic, null, "sk-secreta"));

        var opus = await service.CreateModelAsync(new(connection.Id, null, "claude-opus-5-5"));
        Assert.True(opus.IsDefault);
        Assert.Equal("claude-opus-5-5", opus.Name);

        var haiku = await service.CreateModelAsync(new(connection.Id, "Haiku", "claude-haiku-5-5"));
        Assert.False(haiku.IsDefault);

        await service.SetDefaultModelAsync(haiku.Id);
        Assert.Single(repository.Models, model => model.IsDefault);
        Assert.True(repository.Models.Single(model => model.Id == haiku.Id).IsDefault);
    }

    [Fact]
    public async Task Api_key_is_stored_protected_and_never_returned()
    {
        var repository = new FakeRepository();
        var service = CreateService(repository, new FakeCurrentUser(Owner));

        var connection = await service.CreateConnectionAsync(new("OpenAI", AiProvider.OpenAi, null, "sk-secreta"));
        Assert.True(connection.HasApiKey);
        Assert.Equal("enc:sk-secreta", repository.Connections.Single().ProtectedApiKey);

        // null mantém a chave
        await service.UpdateConnectionAsync(connection.Id, new("OpenAI 2", AiProvider.OpenAi, null, null));
        Assert.Equal("enc:sk-secreta", repository.Connections.Single().ProtectedApiKey);

        // "" remove a chave, mas a OpenAI exige uma
        await Assert.ThrowsAsync<DomainException>(() =>
            service.UpdateConnectionAsync(connection.Id, new("OpenAI", AiProvider.OpenAi, null, "")));

        // o provedor de uma conexão não muda
        await Assert.ThrowsAsync<InvalidInputException>(() =>
            service.UpdateConnectionAsync(connection.Id, new("X", AiProvider.Anthropic, null, null)));
    }

    [Fact]
    public async Task Ai_models_are_listed_per_owner()
    {
        var currentUser = new FakeCurrentUser(Owner);
        var service = CreateService(new FakeRepository(), currentUser);
        var connection = await service.CreateConnectionAsync(new("LM Studio", AiProvider.LmStudio, null, null));
        var model = await service.CreateModelAsync(new(connection.Id, null, "hy-mt3-7b"));

        currentUser.Id = OtherOwner;

        Assert.Empty(await service.ListConnectionsAsync());
        Assert.Empty(await service.ListModelsAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteModelAsync(model.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteConnectionAsync(connection.Id));
    }

    [Fact]
    public async Task Default_model_is_per_owner()
    {
        var repository = new FakeRepository();
        var currentUser = new FakeCurrentUser(Owner);
        var service = CreateService(repository, currentUser);
        var connection = await service.CreateConnectionAsync(new("LM Studio", AiProvider.LmStudio, null, null));
        var firstModel = await service.CreateModelAsync(new(connection.Id, null, "hy-mt3-7b"));

        currentUser.Id = OtherOwner;
        var otherConnection = await service.CreateConnectionAsync(new("Ollama", AiProvider.OpenAiCompatible, "http://host", null));
        var otherModel = await service.CreateModelAsync(new(otherConnection.Id, null, "llama"));

        Assert.True(otherModel.IsDefault); // o primeiro do outro usuário também vira padrão
        Assert.True(repository.Models.Single(model => model.Id == firstModel.Id).IsDefault);
        Assert.Equal(firstModel.Id, (await repository.GetDefaultModelAsync(Owner, default))!.Id);
        Assert.Equal(otherModel.Id, (await repository.GetDefaultModelAsync(OtherOwner, default))!.Id);
    }

    [Fact]
    public async Task Model_cannot_use_another_users_connection()
    {
        var repository = new FakeRepository();
        var currentUser = new FakeCurrentUser(Owner);
        var service = CreateService(repository, currentUser);
        var connection = await service.CreateConnectionAsync(new("LM Studio", AiProvider.LmStudio, null, null));

        currentUser.Id = OtherOwner;

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateModelAsync(new(connection.Id, null, "hy-mt3-7b")));
        Assert.Empty(repository.Models);
    }

    static AiSettingsService CreateService(FakeRepository repository, FakeCurrentUser currentUser) =>
        new(repository, new FakeProtector(), null!, currentUser);

    class FakeProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;

        public string Unprotect(string protectedText) => protectedText["enc:".Length..];
    }

    class FakeRepository : IAiSettingsRepository
    {
        public readonly List<AiConnection> Connections = [];
        public readonly List<AiModel> Models = [];

        public Task<List<AiConnection>> ListConnectionsAsync(string ownerId, CancellationToken ct) =>
            Task.FromResult(Connections.Where(connection => connection.OwnerId == ownerId).ToList());

        public Task<bool> AnyConnectionAsync(CancellationToken ct) => Task.FromResult(Connections.Count > 0);

        public Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(Connections.FirstOrDefault(connection => connection.Id == id));

        public Task<List<AiModel>> ListModelsAsync(string ownerId, CancellationToken ct) =>
            Task.FromResult(Models.Where(model => model.OwnerId == ownerId).ToList());

        public Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(Models.FirstOrDefault(model => model.Id == id));

        public Task<AiModel?> GetDefaultModelAsync(string ownerId, CancellationToken ct) =>
            Task.FromResult(Models.FirstOrDefault(model => model.OwnerId == ownerId && model.IsDefault));

        public Task AdoptOrphansAsync(string ownerId, CancellationToken ct) => throw new NotSupportedException();

        public void Add(AiConnection connection) => Connections.Add(connection);

        public void Add(AiModel model) => Models.Add(model);

        public void Remove(AiConnection connection) => Connections.Remove(connection);

        public void Remove(AiModel model) => Models.Remove(model);

        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
