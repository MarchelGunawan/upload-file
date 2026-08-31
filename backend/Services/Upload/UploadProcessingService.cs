using System.Buffers;
using backend.Configuration;
using backend.Data;
using backend.Model;
using backend.Model.Enums;
using backend.Services.Crypto;
using backend.Services.Messaging;
using backend.Services.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace backend.Services.Upload;

public enum UploadOutcome { Completed, Retriable, Failed }

/// <summary>
/// Orkestrasi pipeline satu file: enkripsi -> persist MetaData (wrap key) -> resumable upload GCS -> finalisasi.
/// Idempoten: aman dijalankan ulang setelah gagal / restart (lanjut dari offset, tidak mulai dari 0).
/// </summary>
public sealed class UploadProcessingService
{
    private readonly AppDbContext _db;
    private readonly IFileEncryptionService _encryption;
    private readonly IGcsUploader _gcs;
    private readonly IUploadEventPublisher _events;
    private readonly UploadOptions _uploadOpt;
    private readonly StorageOptions _storageOpt;
    private readonly ILogger<UploadProcessingService> _logger;
    private readonly ResiliencePipeline _chunkPipeline;

    public UploadProcessingService(
        AppDbContext db,
        IFileEncryptionService encryption,
        IGcsUploader gcs,
        IUploadEventPublisher events,
        IOptions<UploadOptions> uploadOptions,
        IOptions<StorageOptions> storageOptions,
        ILogger<UploadProcessingService> logger)
    {
        _db = db;
        _encryption = encryption;
        _gcs = gcs;
        _events = events;
        _uploadOpt = uploadOptions.Value;
        _storageOpt = storageOptions.Value;
        _logger = logger;

        _chunkPipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>().Handle<IOException>(),
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(1),
            })
            .Build();
    }

    public async Task<UploadOutcome> ProcessAsync(Guid uploadId, CancellationToken ct)
    {
        var job = await _db.UploadJobs.Include(j => j.MetaData).FirstOrDefaultAsync(j => j.Id == uploadId, ct);
        if (job is null)
        {
            _logger.LogWarning("UploadJob {UploadId} tidak ditemukan — dilewati.", uploadId);
            return UploadOutcome.Failed;
        }
        if (job.Status == UploadStatus.Completed)
            return UploadOutcome.Completed;

        job.AttemptCount++;
        job.LastError = null;
        await SaveAsync(job, ct);

        try
        {
            var encReady = job.Status is UploadStatus.Encrypted or UploadStatus.Uploading
                           && !string.IsNullOrEmpty(job.EncPath) && File.Exists(job.EncPath)
                           && job.MetaData is not null;

            if (!encReady)
                await EncryptAsync(job, ct);

            await UploadAsync(job, ct);
            await FinalizeAsync(job, ct);
            return UploadOutcome.Completed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogInformation("Pemrosesan {UploadId} dibatalkan (shutdown) — akan dilanjutkan saat startup berikutnya.", uploadId);
            throw;
        }
        catch (Exception ex)
        {
            var retriable = job.AttemptCount < _uploadOpt.MaxAttempts;
            job.LastError = Truncate(ex.Message, 4000);
            job.UpdatedAt = DateTimeOffset.UtcNow;
            if (!retriable) job.Status = UploadStatus.Failed;
            await SaveAsync(job, CancellationToken.None);

            _logger.Log(retriable ? LogLevel.Warning : LogLevel.Error, ex,
                "Upload {UploadId} gagal (percobaan {Attempt}/{Max}){Final}",
                uploadId, job.AttemptCount, _uploadOpt.MaxAttempts, retriable ? "" : " — final");

            if (!retriable)
                await PublishAsync(job, "failed", ex.Message);

            return retriable ? UploadOutcome.Retriable : UploadOutcome.Failed;
        }
    }

    private async Task EncryptAsync(UploadJob job, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(job.SrcPath) || !File.Exists(job.SrcPath))
            throw new InvalidOperationException($"file sumber staging hilang untuk {job.Id}: {job.SrcPath}");

        job.Status = UploadStatus.Encrypting;
        job.Progress = 0;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(job, ct);
        await PublishAsync(job, "encrypting");

        var objectName = _gcs.BuildObjectName(job.Id, job.OriginalFileName);
        var encPath = Path.Combine(_uploadOpt.StagingPath, $"{job.Id:N}.enc");
        Directory.CreateDirectory(_uploadOpt.StagingPath);

        var result = await _encryption.EncryptAsync(job.SrcPath, encPath, ct);
        var now = DateTimeOffset.UtcNow;

        var meta = job.MetaData ?? new MetaData { Id = Guid.NewGuid(), CreatedDate = now };
        meta.WrapKey = result.WrappedKeyBase64;
        meta.FileNameOriginal = job.OriginalFileName;
        meta.FileNameStored = objectName;
        meta.MimeType = job.MimeType;
        meta.FileSize = result.PlaintextSize;
        meta.FileHash = result.PlaintextSha256Hex;
        meta.KeyId = result.KeyId;
        meta.EncryptionVersion = result.Version;
        meta.EncryptionAlgo = "AES-256-GCM";
        meta.WrapAlgo = "RSA-OAEP-SHA256";
        meta.ChunkSize = result.ChunkSize;
        meta.UserId = job.UserId;
        meta.StorageUrl = _gcs.BuildStorageUrl(objectName);

        if (job.MetaData is null)
        {
            await _db.MetaData.AddAsync(meta, ct);
            job.MetaData = meta;
            job.MetaDataId = meta.Id;
        }

        job.EncPath = encPath;
        job.PlaintextSize = result.PlaintextSize;
        job.EncryptedSize = result.EncryptedSize;
        job.GcsObjectName = objectName;
        // session lama tidak valid lagi bila kita re-enkripsi (isi berubah)
        job.GcsSessionUri = null;
        job.GcsCommittedOffset = 0;
        job.Status = UploadStatus.Encrypted;
        job.UpdatedAt = now;
        await SaveAsync(job, ct);
    }

    private async Task UploadAsync(UploadJob job, CancellationToken ct)
    {
        var encPath = job.EncPath!;
        var total = new FileInfo(encPath).Length;
        job.EncryptedSize = total;

        job.Status = UploadStatus.Uploading;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(job, ct);

        if (string.IsNullOrEmpty(job.GcsSessionUri))
        {
            var metadata = new Dictionary<string, string>
            {
                ["uploadId"] = job.Id.ToString(),
                ["originalName"] = job.OriginalFileName,
                ["sha256"] = job.MetaData!.FileHash,
                ["plaintextSize"] = job.PlaintextSize.ToString(),
            };
            job.GcsSessionUri = await _gcs.InitiateSessionAsync(
                job.GcsObjectName!, "application/octet-stream", total, metadata, ct);
            job.GcsCommittedOffset = 0;
            await SaveAsync(job, ct);
        }
        else
        {
            job.GcsCommittedOffset = await _gcs.QueryOffsetAsync(job.GcsSessionUri, total, ct);
            await SaveAsync(job, ct);
        }

        await PublishAsync(job, "uploading");

        var chunkSize = (int)_storageOpt.ResumableChunkSize;
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            await using var enc = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);

            var offset = job.GcsCommittedOffset;
            var lastEvent = DateTimeOffset.MinValue;
            var minInterval = TimeSpan.FromMilliseconds(_uploadOpt.ProgressEventMinIntervalMs);

            while (offset < total)
            {
                var toRead = (int)Math.Min(chunkSize, total - offset);
                enc.Seek(offset, SeekOrigin.Begin);
                await enc.ReadExactlyAsync(buffer.AsMemory(0, toRead), ct);

                var captured = offset;
                var res = await _chunkPipeline.ExecuteAsync(
                    async token => await _gcs.UploadChunkAsync(
                        job.GcsSessionUri!, buffer.AsMemory(0, toRead), captured, total, token),
                    ct);

                offset = res.Completed ? total : res.CommittedOffset;
                job.GcsCommittedOffset = offset;
                job.Progress = (int)(offset * 100 / total);
                job.UpdatedAt = DateTimeOffset.UtcNow;
                await SaveAsync(job, ct);

                var now = DateTimeOffset.UtcNow;
                if (res.Completed || now - lastEvent >= minInterval)
                {
                    await PublishAsync(job, "uploading");
                    lastEvent = now;
                }

                if (res.Completed) break;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task FinalizeAsync(UploadJob job, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        job.MetaData!.StorageUrl = _gcs.BuildStorageUrl(job.GcsObjectName!);
        job.Status = UploadStatus.Completed;
        job.Progress = 100;
        job.LastError = null;
        job.UpdatedAt = now;
        await SaveAsync(job, ct);

        await PublishAsync(job, "completed");

        // Plaintext .src selalu dihapus.
        TryDelete(job.SrcPath);
        job.SrcPath = null;

        // .enc: dipertahankan (dipindah ke RetainedPath) atau dihapus, tergantung config.
        await RetainOrDeleteEncAsync(job, ct);

        await SaveAsync(job, ct);
    }

    /// <summary>
    /// Bila retensi dimatikan: hapus file .enc. Bila dinyalakan: pindahkan .enc ke RetainedPath.
    /// Best-effort dan idempoten — job sudah Completed dan data aman di GCS, jadi kegagalan
    /// relokasi tidak boleh menggagalkan job.
    /// </summary>
    private Task RetainOrDeleteEncAsync(UploadJob job, CancellationToken ct)
    {
        if (!_uploadOpt.RetainEncryptedFile)
        {
            TryDelete(job.EncPath);
            job.EncPath = null;
            return Task.CompletedTask;
        }

        try
        {
            var dest = Path.Combine(_uploadOpt.RetainedPath, $"{job.Id:N}.enc");
            Directory.CreateDirectory(_uploadOpt.RetainedPath);
            var destFull = Path.GetFullPath(dest);

            if (File.Exists(dest))
            {
                // Target sudah final (mis. resume setelah relokasi sukses sebelumnya).
                if (!string.IsNullOrEmpty(job.EncPath)
                    && Path.GetFullPath(job.EncPath) != destFull
                    && File.Exists(job.EncPath))
                {
                    TryDelete(job.EncPath);
                }
            }
            else if (!string.IsNullOrEmpty(job.EncPath) && File.Exists(job.EncPath))
            {
                File.Move(job.EncPath, dest);
            }
            else
            {
                _logger.LogWarning("retained .enc hilang untuk {JobId} — dilewati (data aman di GCS)", job.Id);
            }

            if (File.Exists(dest))
                job.EncPath = dest;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gagal relokasi .enc yang dipertahankan untuk {JobId} — dilewati (data aman di GCS)", job.Id);
        }

        return Task.CompletedTask;
    }

    private async Task SaveAsync(UploadJob job, CancellationToken ct)
    {
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    private Task PublishAsync(UploadJob job, string status, string? error = null) =>
        _events.PublishAsync(new UploadEvent
        {
            UploadId = job.Id,
            BatchId = job.BatchId,
            FileName = job.OriginalFileName,
            Status = status,
            Progress = job.Progress,
            BytesUploaded = job.GcsCommittedOffset,
            TotalBytes = job.EncryptedSize,
            MetaDataId = job.MetaDataId,
            StorageUrl = job.Status == UploadStatus.Completed ? job.MetaData?.StorageUrl : null,
            Error = error,
            Attempt = job.AttemptCount,
        });

    private void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { _logger.LogDebug(ex, "Gagal hapus staging {Path}", path); }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
