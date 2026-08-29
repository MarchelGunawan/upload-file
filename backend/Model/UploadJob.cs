using backend.Model.Enums;

namespace backend.Model;

/// <summary>
/// State otoritatif satu file dalam pipeline upload. Postgres = source of truth,
/// RabbitMQ hanya cache tampilan.
/// </summary>
public class UploadJob
{
    /// <summary>Sama dengan uploadId yang dipakai frontend.</summary>
    public Guid Id { get; set; }

    public Guid BatchId { get; set; }
    public Guid? MetaDataId { get; set; }
    public MetaData? MetaData { get; set; }

    public Guid UserId { get; set; }

    public UploadStatus Status { get; set; } = UploadStatus.Queued;
    public int Progress { get; set; }

    public string OriginalFileName { get; set; } = default!;
    public string MimeType { get; set; } = default!;

    public string? SrcPath { get; set; }
    public string? EncPath { get; set; }

    public long PlaintextSize { get; set; }
    public long EncryptedSize { get; set; }

    public string? GcsObjectName { get; set; }
    public string? GcsSessionUri { get; set; }
    public long GcsCommittedOffset { get; set; }

    public int AttemptCount { get; set; }
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
