using backend.Data;
using backend.Model;
using Microsoft.EntityFrameworkCore;

namespace backend.Repositories;

public sealed class MetaDataRepository : IMetaDataRepository
{
    private readonly AppDbContext _db;

    public MetaDataRepository(AppDbContext db) => _db = db;

    public Task<MetaData?> GetAsync(Guid id, CancellationToken ct) =>
        _db.MetaData.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task AddAsync(MetaData meta, CancellationToken ct) =>
        await _db.MetaData.AddAsync(meta, ct);

    public Task SaveChangesAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);
}
