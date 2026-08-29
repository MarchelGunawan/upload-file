namespace backend.Configuration;

public sealed class EncryptionOptions
{
    public const string SectionName = "Encryption";

    /// <summary>PEM RSA public key — dipakai untuk wrap DEK per file.</summary>
    public string PublicKeyPath { get; set; } = "Secret-Key/public_key_8_2026.pem";

    /// <summary>PEM RSA private key — hanya dipakai jalur restore/download untuk unwrap DEK.</summary>
    public string PrivateKeyPath { get; set; } = "Secret-Key/private_key_8_2026.pem";

    /// <summary>Identitas keypair yang dipakai (untuk rotasi kunci di masa depan).</summary>
    public string KeyId { get; set; } = "private_key_8_2026";

    /// <summary>Ukuran chunk plaintext per segmen AES-GCM (byte).</summary>
    public int PlaintextChunkSize { get; set; } = 4 * 1024 * 1024;
}
