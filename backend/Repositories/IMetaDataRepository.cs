using backend.Model;

namespace backend.Repositories;

public interface IMetaDataRepository
{
    Task<MetaData?> GetAsync(Guid id, CancellationToken ct);
    Task AddAsync(MetaData meta, CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
}
