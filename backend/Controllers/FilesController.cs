using backend.Configuration;
using backend.Model.Enums;
using backend.Repositories;
using backend.Services.Crypto;
using backend.Services.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace backend.Controllers;

[ApiController]
[Route("api/files")]
public sealed class FilesController : ControllerBase
{
    private readonly IUploadJobRepository _jobs;
    private readonly IGcsUploader _gcs;
    private readonly IFileEncryptionService _encryption;
    private readonly UploadOptions _opt;

    public FilesController(
        IUploadJobRepository jobs,
        IGcsUploader gcs,
        IFileEncryptionService encryption,
        IOptions<UploadOptions> opt)
    {
        _jobs = jobs;
        _gcs = gcs;
        _encryption = encryption;
        _opt = opt.Value;
    }

    /// <summary>Restore: unduh amplop dari GCS, unwrap DEK (private key), dekripsi + verifikasi, stream ke klien.</summary>
    [HttpGet("{uploadId:guid}/download")]
    public async Task<IActionResult> Download(Guid uploadId, CancellationToken ct)
    {
        var job = await _jobs.GetAsync(uploadId, ct);
        if (job is null || job.MetaData is null) return NotFound();
        if (job.Status != UploadStatus.Completed || string.IsNullOrEmpty(job.GcsObjectName))
            return Problem($"File belum siap (status '{job.Status}').", statusCode: StatusCodes.Status409Conflict);

        Directory.CreateDirectory(_opt.StagingPath);
        var tmp = Path.Combine(_opt.StagingPath, $"{uploadId:N}.restore.enc");
        try
        {
            await _gcs.DownloadToFileAsync(job.GcsObjectName, tmp, ct);

            Response.ContentType = job.MetaData.MimeType;
            Response.Headers.ContentDisposition =
                $"attachment; filename=\"{Uri.EscapeDataString(job.MetaData.FileNameOriginal)}\"";

            await _encryption.DecryptAsync(tmp, Response.Body, ct);
            return new EmptyResult();
        }
        finally
        {
            try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { /* ignore */ }
        }
    }
}
