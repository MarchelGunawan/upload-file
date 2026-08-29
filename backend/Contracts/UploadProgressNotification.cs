namespace backend.Contracts;

/// <summary>
/// Payload yang dikirim Hub ke browser lewat SignalR (event <c>uploadProgress</c>).
/// Mirror <c>UploadEvent</c> RabbitMQ — cache tampilan, bukan state otoritatif.
/// Klien tetap ambil snapshot lewat <c>SubscribeBatch</c> / REST untuk kebenaran.
/// </summary>
public sealed record UploadProgressNotification(
    Guid UploadId,
    Guid BatchId,
    string FileName,
    string Status,
    int Progress,
    long BytesUploaded,
    long TotalBytes,
    Guid? MetaDataId,
    string? StorageUrl,
    string? Error,
    int Attempt,
    DateTimeOffset Timestamp);
