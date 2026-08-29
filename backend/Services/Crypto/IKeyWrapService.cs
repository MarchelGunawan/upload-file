namespace backend.Services.Crypto;

/// <summary>
/// Envelope encryption: wrap DEK (AES-256, 32 byte) dengan RSA-OAEP.
/// Wrap pakai public key, unwrap pakai private key.
/// </summary>
public interface IKeyWrapService
{
    string KeyId { get; }

    /// <summary>Wrap DEK plaintext -> ciphertext RSA (256 byte untuk RSA-2048).</summary>
    byte[] WrapKey(ReadOnlySpan<byte> dek);

    /// <summary>Unwrap DEK. Membutuhkan private key (hanya jalur restore).</summary>
    byte[] UnwrapKey(byte[] wrappedKey);
}
