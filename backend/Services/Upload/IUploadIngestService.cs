using backend.Contracts;

namespace backend.Services.Upload;

public interface IUploadIngestService
{
    Task<UploadBatchResponse> IngestAsync(IFormFileCollection files, Guid userId, CancellationToken ct);
}
