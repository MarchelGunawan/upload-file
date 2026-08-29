using backend.Configuration;
using backend.Contracts;
using backend.Data;
using backend.Model;
using backend.Model.Enums;
using Microsoft.Extensions.Options;

namespace backend.Services.Upload;

public sealed class UploadIngestService : IUploadIngestService
{
    private readonly AppDbContext _db;
    private readonly UploadJobQueue _queue;
    private readonly UploadOptions _opt;
    private readonly ILogger<UploadIngestService> _logger;

    public UploadIngestService(
        AppDbContext db,
        UploadJobQueue queue,
        IOptions<UploadOptions> options,
        ILogger<UploadIngestService> logger)
    {
        _db = db;
        _queue = queue;
        _opt = options.Value;
        _logger = logger;
    }

    public async Task<UploadBatchResponse> IngestAsync(IFormFileCollection files, Guid userId, CancellationToken ct)
    {
        if (files is null || files.Count == 0)
            throw new ArgumentException("Tidak ada file di request.", nameof(files));
        if (files.Count > _opt.MaxBatchFiles)
            throw new ArgumentException($"Jumlah file melebihi batas batch ({_opt.MaxBatchFiles}).", nameof(files));
        foreach (var f in files)
        {
            if (f.Length <= 0)
                throw new ArgumentException($"File '{f.FileName}' kosong.", nameof(files));
            if (f.Length > _opt.MaxFileSizeBytes)
                throw new ArgumentException($"File '{f.FileName}' melebihi batas ukuran ({_opt.MaxFileSizeBytes} byte).", nameof(files));
        }

        Directory.CreateDirectory(_opt.StagingPath);
        var batchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var jobs = new List<UploadJob>(files.Count);

        foreach (var file in files)
        {
            var uploadId = Guid.NewGuid();
            var srcPath = Path.Combine(_opt.StagingPath, $"{uploadId:N}.src");

            await using (var dst = new FileStream(srcPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             1 << 20, FileOptions.Asynchronous))
            {
                await file.CopyToAsync(dst, ct);
            }

            jobs.Add(new UploadJob
            {
                Id = uploadId,
                BatchId = batchId,
                UserId = userId,
                Status = UploadStatus.Queued,
                OriginalFileName = SanitizeName(file.FileName),
                MimeType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
                SrcPath = srcPath,
                PlaintextSize = file.Length,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        _db.UploadJobs.AddRange(jobs);
        await _db.SaveChangesAsync(ct);

        foreach (var job in jobs)
            await _queue.EnqueueAsync(job.Id, ct);

        _logger.LogInformation("Batch {BatchId}: {Count} file diterima dari user {UserId}.", batchId, jobs.Count, userId);

        return new UploadBatchResponse(
            batchId,
            jobs.Select(j => new UploadItemAccepted(j.Id, j.OriginalFileName, "queued")).ToList());
    }

    private static string SanitizeName(string? raw)
    {
        var name = Path.GetFileName(raw ?? "").Trim();
        return string.IsNullOrEmpty(name) ? "file" : name;
    }
}
