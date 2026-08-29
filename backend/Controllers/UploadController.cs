using backend.Contracts;
using backend.Model.Enums;
using backend.Repositories;
using backend.Services.Upload;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

[ApiController]
[Route("api/uploads")]
public sealed class UploadController : ControllerBase
{
    private readonly IUploadIngestService _ingest;
    private readonly IUploadJobRepository _jobs;
    private readonly UploadStatusQuery _status;
    private readonly UploadJobQueue _queue;

    public UploadController(
        IUploadIngestService ingest, IUploadJobRepository jobs, UploadStatusQuery status, UploadJobQueue queue)
    {
        _ingest = ingest;
        _jobs = jobs;
        _status = status;
        _queue = queue;
    }

    /// <summary>Terima batch file (multipart/form-data). Proses enkripsi + upload berjalan async.</summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestFormLimits(MultipartBodyLengthLimit = long.MaxValue)]
    [DisableRequestSizeLimit]
    [ProducesResponseType(typeof(UploadBatchResponse), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<UploadBatchResponse>> Upload(
        [FromForm] IFormFileCollection files, [FromForm] Guid? userId, CancellationToken ct)
    {
        try
        {
            var result = await _ingest.IngestAsync(files, userId ?? Guid.Empty, ct);
            return AcceptedAtAction(nameof(GetBatch), new { batchId = result.BatchId }, result);
        }
        catch (ArgumentException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpGet("{uploadId:guid}")]
    [ProducesResponseType(typeof(UploadStatusResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<UploadStatusResponse>> Get(Guid uploadId, CancellationToken ct)
    {
        var status = await _status.GetAsync(uploadId, ct);
        return status is null ? NotFound() : status;
    }

    [HttpGet("batch/{batchId:guid}")]
    [ProducesResponseType(typeof(BatchStatusResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BatchStatusResponse>> GetBatch(Guid batchId, CancellationToken ct)
    {
        var batch = await _status.GetBatchAsync(batchId, ct);
        return batch is null ? NotFound() : batch;
    }

    [HttpPost("{uploadId:guid}/retry")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<ActionResult> Retry(Guid uploadId, CancellationToken ct)
    {
        var job = await _jobs.GetAsync(uploadId, ct);
        if (job is null) return NotFound();
        if (job.Status != UploadStatus.Failed)
            return Problem($"Job berstatus '{job.Status}', hanya job 'failed' yang bisa di-retry.",
                statusCode: StatusCodes.Status409Conflict);

        var encReady = !string.IsNullOrEmpty(job.EncPath) && System.IO.File.Exists(job.EncPath) && job.MetaDataId is not null;
        job.Status = encReady ? UploadStatus.Encrypted : UploadStatus.Queued;
        job.AttemptCount = 0;
        job.LastError = null;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await _jobs.SaveChangesAsync(ct);
        await _queue.EnqueueAsync(uploadId, ct);

        return Accepted();
    }
}
