using PdfTranslator.Application.Translations;

namespace PdfTranslator.Api.Workers;

/// <summary>
/// Processa uma tradução por vez (o LM Studio só aguenta bem uma). Só orquestra escopo, espera e log;
/// o trabalho em si está no TranslationProcessor.
/// </summary>
public class TranslationWorker(IServiceScopeFactory scopes, ILogger<TranslationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Se a API caiu no meio de uma tradução, ela volta para a fila e continua de onde parou.
        using (var scope = scopes.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TranslationProcessor>().RequeueInterruptedAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            using var scope = scopes.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<TranslationProcessor>();
            var id = await processor.StartNextInQueueAsync(ct);
            if (id == null) { await Task.Delay(3000, ct); continue; }

            try
            {
                if (await processor.TranslateAsync(id.Value, ct)) log.LogInformation("Tradução {Id} concluída", id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { } // desligando: retoma no próximo start
            catch (Exception e)
            {
                log.LogError(e, "Tradução {Id} falhou", id);
                using var freshScope = scopes.CreateScope();
                await freshScope.ServiceProvider.GetRequiredService<TranslationProcessor>().RecordFailureAsync(id.Value, e.Message, ct);
            }
        }
    }
}
