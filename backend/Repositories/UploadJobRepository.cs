using backend.Data;
using backend.Model;
using backend.Model.Enums;
using Microsoft.EntityFrameworkCore;

namespace backend.Repositories;

public sealed class UploadJobRepository : IUploadJobRepository
{
    private readonly AppDbContext _db;

    public UploadJobRepository(AppDbContext db) => _db = db;

    public Task<UploadJob?> GetAsync(Guid id, CancellationToken ct) =>
        _db.UploadJobs.Include(x => x.MetaData).FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<UploadJob>> GetByBatchAsync(Guid batchId, CancellationToken ct) =>
        await _db.UploadJobs.AsNoTracking()
            .Include(x => x.MetaData)
            .Where(x => x.BatchId == batchId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<UploadJob>> GetNonTerminalAsync(CancellationToken ct) =>
        await _db.UploadJobs
            .Where(x => x.Status != UploadStatus.Completed && x.Status != UploadStatus.Failed)
            .ToListAsync(ct);

    public async Task AddAsync(UploadJob job, CancellationToken ct) =>
        await _db.UploadJobs.AddAsync(job, ct);

    public Task SaveChangesAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);
}
