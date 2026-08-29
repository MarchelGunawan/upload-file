using backend.Model;

namespace backend.Repositories;

public interface IUploadJobRepository
{
    Task<UploadJob?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<UploadJob>> GetByBatchAsync(Guid batchId, CancellationToken ct);
    Task<IReadOnlyList<UploadJob>> GetNonTerminalAsync(CancellationToken ct);
    Task AddAsync(UploadJob job, CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
}
