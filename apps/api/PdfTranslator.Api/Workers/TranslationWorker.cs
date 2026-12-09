using PdfTranslator.Application.Translations;

namespace PdfTranslator.Api.Workers;

/// <summary>
/// Processa uma tradução por vez (o LM Studio só aguenta bem uma). Só orquestra escopo, espera e log;
/// o trabalho em si está no TranslationProcessor.
/// </summary>
public class TranslationWorker(IServiceScopeFactory scopeFactory, ILogger<TranslationWorker> logger) : BackgroundService
{
    static readonly TimeSpan EmptyQueueDelay = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Se a API caiu no meio de uma tradução, ela volta para a fila e continua de onde parou.
        using (var startupScope = scopeFactory.CreateScope())
        {
            var startupProcessor = startupScope.ServiceProvider.GetRequiredService<TranslationProcessor>();
            await startupProcessor.RequeueInterruptedAsync(ct);
        }

        while (!ct.IsCancellationRequested)
        {
            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<TranslationProcessor>();

            var translationId = await processor.StartNextInQueueAsync(ct);
            if (translationId == null)
            {
                await Task.Delay(EmptyQueueDelay, ct);
                continue;
            }

            await ProcessAsync(processor, translationId.Value, ct);
        }
    }

    async Task ProcessAsync(TranslationProcessor processor, Guid translationId, CancellationToken ct)
    {
        try
        {
            bool completed = await processor.TranslateAsync(translationId, ct);
            if (completed)
            {
                logger.LogInformation("Tradução {Id} concluída", translationId);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Desligando: retoma no próximo start.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Tradução {Id} falhou", translationId);

            // Escopo novo: o contexto de quem falhou pode ter ficado inconsistente.
            using var failureScope = scopeFactory.CreateScope();
            var failureProcessor = failureScope.ServiceProvider.GetRequiredService<TranslationProcessor>();
            await failureProcessor.RecordFailureAsync(translationId, exception.Message, ct);
        }
    }
}
