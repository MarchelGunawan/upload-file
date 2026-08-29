using backend.Model;

namespace backend.Contracts;

public sealed record UploadItemAccepted(Guid UploadId, string FileName, string Status);

public sealed record UploadBatchResponse(Guid BatchId, IReadOnlyList<UploadItemAccepted> Items);

public sealed record UploadStatusResponse(
    Guid UploadId,
    Guid BatchId,
    string Status,
    int Progress,
    string FileName,
    long BytesUploaded,
    long TotalBytes,
    Guid? MetaDataId,
    string? StorageUrl,
    string? Error,
    int Attempt,
    DateTimeOffset UpdatedAt)
{
    public static UploadStatusResponse From(UploadJob j) => new(
        j.Id, j.BatchId, j.Status.ToString().ToLowerInvariant(), j.Progress, j.OriginalFileName,
        j.GcsCommittedOffset, j.EncryptedSize, j.MetaDataId, j.MetaData?.StorageUrl, j.LastError,
        j.AttemptCount, j.UpdatedAt);
}

public sealed record BatchStatusResponse(
    Guid BatchId,
    int OverallProgress,
    IReadOnlyList<UploadStatusResponse> Items);
