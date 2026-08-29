namespace backend.Configuration;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Bucket { get; set; } = default!;

    /// <summary>Path ke service account JSON GCS. Diabaikan bila EmulatorHost diisi.</summary>
    public string CredentialsPath { get; set; } = "Secret-Key/secret-key-gcs.json";

    /// <summary>Prefix nama objek di bucket.</summary>
    public string ObjectPrefix { get; set; } = "uploads";

    /// <summary>Ukuran chunk resumable upload (byte). Wajib kelipatan 256 KiB.</summary>
    public long ResumableChunkSize { get; set; } = 8 * 1024 * 1024;

    /// <summary>Base URL emulator (mis. fake-gcs-server). Kosong = pakai GCS asli.</summary>
    public string? EmulatorHost { get; set; }
}
