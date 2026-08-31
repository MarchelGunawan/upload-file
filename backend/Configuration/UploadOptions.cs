namespace backend.Configuration;

public sealed class UploadOptions
{
    public const string SectionName = "Upload";

    /// <summary>Folder staging untuk file mentah (.src) dan terenkripsi (.enc).</summary>
    public string StagingPath { get; set; } = "staging";

    /// <summary>Jumlah file yang diproses paralel oleh background worker.</summary>
    public int MaxParallelFiles { get; set; } = 3;

    public long MaxFileSizeBytes { get; set; } = 5L * 1024 * 1024 * 1024;

    public int MaxBatchFiles { get; set; } = 50;

    /// <summary>Jeda minimum antar event progress per file (ms) supaya RabbitMQ tidak dibanjiri.</summary>
    public int ProgressEventMinIntervalMs { get; set; } = 750;

    /// <summary>Maksimum percobaan otomatis sebelum job ditandai Failed permanen.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>
    /// Bila true, file <c>.enc</c> tidak dihapus setelah upload GCS sukses;
    /// dipindahkan ke <see cref="RetainedPath"/>. File <c>.src</c> (plaintext) tetap selalu dihapus.
    /// </summary>
    public bool RetainEncryptedFile { get; set; } = false;

    /// <summary>
    /// Folder tempat file <c>.enc</c> yang dipertahankan disimpan; harus berbeda dari <see cref="StagingPath"/>.
    /// </summary>
    public string RetainedPath { get; set; } = "staging/retained";
}
