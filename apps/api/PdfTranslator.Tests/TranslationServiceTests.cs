using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Tests;

/// <summary>Cada usuário só vê e mexe nas próprias traduções.</summary>
public class TranslationServiceTests
{
    const string Owner = "usuario-a";
    const string OtherOwner = "usuario-b";

    [Fact]
    public async Task Another_users_translation_is_not_found()
    {
        var repository = new FakeTranslationRepository();
        var othersTranslation = repository.AddNew(OtherOwner);
        var service = CreateService(repository, Owner);

        await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(othersTranslation.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => service.PauseAsync(othersTranslation.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteAsync(othersTranslation.Id));
        Assert.Equal(TranslationStatus.Queued, othersTranslation.Status);
    }

    [Fact]
    public async Task List_shows_only_own_translations()
    {
        var repository = new FakeTranslationRepository();
        var ownTranslation = repository.AddNew(Owner);
        repository.AddNew(OtherOwner);
        var service = CreateService(repository, Owner);

        var page = await service.ListAsync(cursor: null, limit: null);
        var summary = await service.SummaryAsync(TranslationFilter.None);

        Assert.Equal(ownTranslation.Id, Assert.Single(page.Items).Id);
        Assert.Equal(1, summary.Total);
    }

    [Fact]
    public async Task Start_now_does_not_pause_another_users_translation()
    {
        var repository = new FakeTranslationRepository();
        var othersRunning = repository.AddNew(OtherOwner);
        othersRunning.Start();
        var ownQueued = repository.AddNew(Owner);
        var service = CreateService(repository, Owner);

        await service.StartNowAsync(ownQueued.Id);

        Assert.Equal(TranslationStatus.Translating, othersRunning.Status);
        Assert.NotNull(ownQueued.PrioritizedAt);
    }

    static TranslationService CreateService(FakeTranslationRepository repository, string currentUserId) =>
        new(repository, files: null!, pdfReader: null!, pdfWriter: null!, new FakeCurrentUser(currentUserId));

    /// <summary>Guarda em memória; filtra só pelo dono (busca, status e cursor são do banco, testados à parte).</summary>
    class FakeTranslationRepository : ITranslationRepository
    {
        readonly List<Translation> translations = [];

        public Translation AddNew(string ownerId)
        {
            var translation = new Translation(ownerId, "livro.pdf", "pt");
            translations.Add(translation);
            return translation;
        }

        public Task<Translation?> GetAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(translations.FirstOrDefault(translation => translation.Id == id));

        public Task<List<Translation>> ListAsync(
            string ownerId,
            TranslationFilter filter,
            TranslationCursor? after,
            int count,
            CancellationToken ct) =>
            Task.FromResult(OwnedBy(ownerId).Take(count).ToList());

        public Task<Dictionary<TranslationStatus, int>> CountByStatusAsync(
            string ownerId,
            TranslationFilter filter,
            CancellationToken ct) =>
            Task.FromResult(OwnedBy(ownerId)
                .GroupBy(translation => translation.Status)
                .ToDictionary(group => group.Key, group => group.Count()));

        public Task<List<Guid>> TranslatingIdsAsync(CancellationToken ct) =>
            Task.FromResult(translations
                .Where(translation => translation.Status == TranslationStatus.Translating)
                .Select(translation => translation.Id)
                .ToList());

        public void Remove(Translation translation) => translations.Remove(translation);

        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;

        public Task AdoptOrphansAsync(string ownerId, CancellationToken ct) => throw new NotSupportedException();

        public Task<Translation?> NextInQueueAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task RequeueInterruptedAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReloadAsync(Translation translation, CancellationToken ct) => throw new NotSupportedException();

        public Task<Dictionary<(int Page, int Index), Segment>> GetSegmentsAsync(Guid translationId, CancellationToken ct) =>
            throw new NotSupportedException();

        public void Add(Translation translation) => translations.Add(translation);

        public void AddSegment(Segment segment) => throw new NotSupportedException();

        public void ReplaceSegment(Segment segment) => throw new NotSupportedException();

        IEnumerable<Translation> OwnedBy(string ownerId) => translations.Where(translation => translation.OwnerId == ownerId);
    }
}
