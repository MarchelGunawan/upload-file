namespace backend.Services.Crypto;

public sealed record EncryptionResult(
    long PlaintextSize,
    long EncryptedSize,
    string PlaintextSha256Hex,
    string WrappedKeyBase64,
    int ChunkSize,
    long ChunkCount,
    byte Version,
    string KeyId);

public interface IFileEncryptionService
{
    /// <summary>
    /// Enkripsi <paramref name="sourcePath"/> ke <paramref name="destPath"/> secara streaming
    /// (AES-256-GCM per chunk). DEK acak per file, di-wrap RSA-OAEP dan ditaruh di header amplop.
    /// </summary>
    Task<EncryptionResult> EncryptAsync(string sourcePath, string destPath, CancellationToken ct);

    /// <summary>Dekripsi amplop .enc ke <paramref name="destination"/>, verifikasi tiap tag + hash plaintext.</summary>
    Task DecryptAsync(string encPath, Stream destination, CancellationToken ct);
}
