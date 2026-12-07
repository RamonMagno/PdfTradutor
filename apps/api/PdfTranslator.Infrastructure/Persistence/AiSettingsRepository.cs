using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Infrastructure.Persistence;

public class AiSettingsRepository(AppDbContext db) : IAiSettingsRepository
{
    public Task<List<AiConnection>> ListConnectionsAsync(CancellationToken ct) => db.AiConnections.OrderBy(c => c.Name).ToListAsync(ct);
    public Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct) => db.AiConnections.FirstOrDefaultAsync(c => c.Id == id, ct);
    public Task<List<AiModel>> ListModelsAsync(CancellationToken ct) => db.AiModels.OrderBy(m => m.Name).ToListAsync(ct);
    public Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct) => db.AiModels.FirstOrDefaultAsync(m => m.Id == id, ct);
    public Task<AiModel?> GetDefaultModelAsync(CancellationToken ct) => db.AiModels.FirstOrDefaultAsync(m => m.IsDefault, ct);

    public void Add(AiConnection connection) => db.AiConnections.Add(connection);
    public void Add(AiModel model) => db.AiModels.Add(model);
    public void Remove(AiConnection connection) => db.AiConnections.Remove(connection);
    public void Remove(AiModel model) => db.AiModels.Remove(model);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
