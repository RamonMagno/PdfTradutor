using Microsoft.EntityFrameworkCore;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Domain.Ai;

namespace PdfTranslator.Infrastructure.Persistence;

public class AiSettingsRepository(AppDbContext dbContext) : IAiSettingsRepository
{
    public Task<List<AiConnection>> ListConnectionsAsync(CancellationToken ct) =>
        dbContext.AiConnections
            .OrderBy(connection => connection.Name)
            .ToListAsync(ct);


    public Task<AiConnection?> GetConnectionAsync(Guid id, CancellationToken ct) =>
        dbContext.AiConnections.FirstOrDefaultAsync(connection => connection.Id == id, ct);

    public Task<List<AiModel>> ListModelsAsync(CancellationToken ct) =>
        dbContext.AiModels
            .OrderBy(model => model.Name)
            .ToListAsync(ct);

    public Task<AiModel?> GetModelAsync(Guid id, CancellationToken ct) =>
        dbContext.AiModels.FirstOrDefaultAsync(model => model.Id == id, ct);

    public Task<AiModel?> GetDefaultModelAsync(CancellationToken ct) =>
        dbContext.AiModels.FirstOrDefaultAsync(model => model.IsDefault, ct);

    public void Add(AiConnection connection) => dbContext.AiConnections.Add(connection);

    public void Add(AiModel model) => dbContext.AiModels.Add(model);

    public void Remove(AiConnection connection) => dbContext.AiConnections.Remove(connection);

    public void Remove(AiModel model) => dbContext.AiModels.Remove(model);

    public Task SaveAsync(CancellationToken ct) => dbContext.SaveChangesAsync(ct);
}
