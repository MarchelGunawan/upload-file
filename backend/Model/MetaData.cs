namespace backend.Model;

public class MetaData
{
    public Guid Id { get; set; }

    /// <summary>DEK AES-256 per file yang sudah di-wrap RSA-OAEP, disimpan base64.</summary>
    public string WrapKey { get; set; } = default!;

    public string FileNameOriginal { get; set; } = default!;
    public string FileNameStored { get; set; } = default!;
    public string MimeType { get; set; } = default!;

    /// <summary>Ukuran plaintext asli (byte). long supaya tidak overflow di atas 2 GB.</summary>
    public long FileSize { get; set; }

    public string StorageUrl { get; set; } = default!;
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedDate { get; set; }
    public bool IsDeleted { get; set; }

    /// <summary>SHA-256 (hex) dari plaintext asli — integritas end-to-end.</summary>
    public string FileHash { get; set; } = default!;

    // --- metadata kripto ---
    public string KeyId { get; set; } = default!;
    public byte EncryptionVersion { get; set; }
    public string EncryptionAlgo { get; set; } = "AES-256-GCM";
    public string WrapAlgo { get; set; } = "RSA-OAEP-SHA256";
    public int ChunkSize { get; set; }
}
