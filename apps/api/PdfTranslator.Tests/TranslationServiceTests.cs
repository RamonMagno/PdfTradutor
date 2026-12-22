using PdfTranslator.Application;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Application.Translations;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Tests;

public class TranslationServiceTests
{
    [Fact]
    public async Task Start_now_prioritizes_and_pauses_the_running_translation()
    {
        var repository = new FakeTranslationRepository();
        var running = repository.AddNew();
        running.Start();
        var queued = repository.AddNew();
        var service = new TranslationService(repository, files: null!, pdfReader: null!, pdfWriter: null!);

        await service.StartNowAsync(queued.Id);

        Assert.Equal(TranslationStatus.Paused, running.Status);
        Assert.NotNull(queued.PrioritizedAt);
    }

    /// <summary>Guarda em memória; só o que o StartNowAsync usa.</summary>
    class FakeTranslationRepository : ITranslationRepository
    {
        readonly List<Translation> translations = [];

        public Translation AddNew()
        {
            var translation = new Translation("livro.pdf", "pt");
            translations.Add(translation);
            return translation;
        }

        public Task<Translation?> GetAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(translations.FirstOrDefault(translation => translation.Id == id));

        public Task<List<Translation>> ListAsync(
            TranslationFilter filter,
            TranslationCursor? after,
            int count,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Dictionary<TranslationStatus, int>> CountByStatusAsync(TranslationFilter filter, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<List<Guid>> TranslatingIdsAsync(CancellationToken ct) =>
            Task.FromResult(translations
                .Where(translation => translation.Status == TranslationStatus.Translating)
                .Select(translation => translation.Id)
                .ToList());

        public void Remove(Translation translation) => translations.Remove(translation);

        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;


        public Task<Translation?> NextInQueueAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task RequeueInterruptedAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReloadAsync(Translation translation, CancellationToken ct) => throw new NotSupportedException();

        public Task<Dictionary<(int Page, int Index), Segment>> GetSegmentsAsync(Guid translationId, CancellationToken ct) =>
            throw new NotSupportedException();

        public void Add(Translation translation) => translations.Add(translation);

        public void AddSegment(Segment segment) => throw new NotSupportedException();

        public void ReplaceSegment(Segment segment) => throw new NotSupportedException();
    }
}
