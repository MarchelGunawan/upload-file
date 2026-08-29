namespace backend.Services.Storage;

public readonly record struct GcsChunkResult(bool Completed, long CommittedOffset);

/// <summary>
/// Resumable upload GCS level-protokol. Session URI + offset dipersist pemanggil
/// supaya bisa lanjut dari byte terakhir setelah gagal / restart proses.
/// </summary>
public interface IGcsUploader
{
    string BuildObjectName(Guid uploadId, string originalFileName);
    string BuildStorageUrl(string objectName);

    Task<string> InitiateSessionAsync(
        string objectName, string contentType, long totalSize,
        IReadOnlyDictionary<string, string>? customMetadata, CancellationToken ct);

    /// <summary>Tanya GCS berapa byte yang sudah diterima untuk session ini.</summary>
    Task<long> QueryOffsetAsync(string sessionUri, long totalSize, CancellationToken ct);

    /// <summary>Kirim satu chunk mulai <paramref name="offset"/>. Chunk (kecuali terakhir) wajib kelipatan 256 KiB.</summary>
    Task<GcsChunkResult> UploadChunkAsync(
        string sessionUri, ReadOnlyMemory<byte> chunk, long offset, long totalSize, CancellationToken ct);

    /// <summary>Unduh objek (amplop .enc) dari GCS ke file lokal.</summary>
    Task DownloadToFileAsync(string objectName, string destPath, CancellationToken ct);
}
