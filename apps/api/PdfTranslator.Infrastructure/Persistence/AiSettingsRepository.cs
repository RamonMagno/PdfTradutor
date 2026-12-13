using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Infrastructure.Persistence;

public class AiSettingsRepository(AppDbContext dbContext) : IAiSettingsRepository
{
    public Task<List<AiConnection>> ListConnectionsAsync(string ownerId, CancellationToken ct) =>
        dbContext.AiConnections
            .Where(connection => connection.OwnerId == ownerId)
            .OrderBy(connection => connection.Name)
            .ToListAsync(ct);

    public Task<bool> AnyConnectionAsync(CancellationToken ct) => dbContext.AiConnections.AnyAsync(ct);

    public Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct) =>
        dbContext.AiConnections.FirstOrDefaultAsync(connection => connection.Id == id, ct);

    public Task<List<AiModel>> ListModelsAsync(string ownerId, CancellationToken ct) =>
        dbContext.AiModels
            .Where(model => model.OwnerId == ownerId)
            .OrderBy(model => model.Name)
            .ToListAsync(ct);

    public Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct) =>
        dbContext.AiModels.FirstOrDefaultAsync(model => model.Id == id, ct);

    public Task<AiModel?> GetDefaultModelAsync(string ownerId, CancellationToken ct) =>
        dbContext.AiModels.FirstOrDefaultAsync(model => model.OwnerId == ownerId && model.IsDefault, ct);

    public async Task AdoptOrphansAsync(string ownerId, CancellationToken ct)
    {
        await dbContext.AiConnections
            .Where(connection => connection.OwnerId == "")
            .ExecuteUpdateAsync(setters => setters.SetProperty(connection => connection.OwnerId, ownerId), ct);
        await dbContext.AiModels
            .Where(model => model.OwnerId == "")
            .ExecuteUpdateAsync(setters => setters.SetProperty(model => model.OwnerId, ownerId), ct);
    }

    public void Add(AiConnection connection) => dbContext.AiConnections.Add(connection);

    public void Add(AiModel model) => dbContext.AiModels.Add(model);

    public void Remove(AiConnection connection) => dbContext.AiConnections.Remove(connection);

    public void Remove(AiModel model) => dbContext.AiModels.Remove(model);

    public Task SaveAsync(CancellationToken ct) => dbContext.SaveChangesAsync(ct);
}
