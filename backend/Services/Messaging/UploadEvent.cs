namespace backend.Services.Messaging;

/// <summary>Payload event progress ke RabbitMQ. Cache tampilan — bukan state otoritatif.</summary>
public sealed record UploadEvent
{
    public required Guid UploadId { get; init; }
    public required Guid BatchId { get; init; }
    public required string FileName { get; init; }
    public required string Status { get; init; }
    public int Progress { get; init; }
    public long BytesUploaded { get; init; }
    public long TotalBytes { get; init; }
    public Guid? MetaDataId { get; init; }
    public string? StorageUrl { get; init; }
    public string? Error { get; init; }
    public int Attempt { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}
