using backend.Contracts;
using backend.Repositories;

namespace backend.Services.Upload;

/// <summary>
/// Sumber tunggal bentuk snapshot status upload dari Postgres (source of truth).
/// Dipakai <c>UploadController</c> (REST) dan <c>UploadProgressHub</c> (SignalR).
/// </summary>
public sealed class UploadStatusQuery
{
    private readonly IUploadJobRepository _jobs;

    public UploadStatusQuery(IUploadJobRepository jobs) => _jobs = jobs;

    public async Task<UploadStatusResponse?> GetAsync(Guid uploadId, CancellationToken ct)
    {
        var job = await _jobs.GetAsync(uploadId, ct);
        return job is null ? null : UploadStatusResponse.From(job);
    }

    public async Task<BatchStatusResponse?> GetBatchAsync(Guid batchId, CancellationToken ct)
    {
        var jobs = await _jobs.GetByBatchAsync(batchId, ct);
        if (jobs.Count == 0) return null;

        var items = jobs.Select(UploadStatusResponse.From).ToList();
        var overall = (int)items.Average(i => (double)i.Progress);
        return new BatchStatusResponse(batchId, overall, items);
    }
}
