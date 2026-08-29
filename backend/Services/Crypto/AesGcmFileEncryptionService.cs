using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using backend.Configuration;
using Microsoft.Extensions.Options;

namespace backend.Services.Crypto;

public sealed class AesGcmFileEncryptionService : IFileEncryptionService
{
    private const int DekSize = 32; // AES-256
    private const int FileBufferSize = 1 << 20;

    private readonly IKeyWrapService _keyWrap;
    private readonly int _chunkSize;

    public AesGcmFileEncryptionService(IKeyWrapService keyWrap, IOptions<EncryptionOptions> options)
    {
        _keyWrap = keyWrap;
        _chunkSize = options.Value.PlaintextChunkSize;
        if (_chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(options), "PlaintextChunkSize harus > 0");
    }

    public async Task<EncryptionResult> EncryptAsync(string sourcePath, string destPath, CancellationToken ct)
    {
        var dek = new byte[DekSize];
        RandomNumberGenerator.Fill(dek);

        try
        {
            byte[] wrappedKey = _keyWrap.WrapKey(dek);

            await using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                FileBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                FileBufferSize, FileOptions.Asynchronous);

            // header placeholder — hash di-patch setelah stream selesai
            var header = new byte[EncryptionEnvelope.HeaderSize];
            EncryptionEnvelope.WriteHeader(header, new EncryptionEnvelope.Header(
                EncryptionEnvelope.Version, EncryptionEnvelope.WrapAlgoRsaOaepSha256,
                _chunkSize, PlaintextLength: 0, new byte[32], wrappedKey));
            await dst.WriteAsync(header, ct);

            using var gcm = new AesGcm(dek, EncryptionEnvelope.TagSize);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var plainBuf = ArrayPool<byte>.Shared.Rent(_chunkSize);
            var cipherBuf = ArrayPool<byte>.Shared.Rent(_chunkSize);
            var nonce = new byte[EncryptionEnvelope.NonceSize];
            var aad = new byte[EncryptionEnvelope.AadSize];
            var tag = new byte[EncryptionEnvelope.TagSize];
            var lenPrefix = new byte[4];

            long plaintextTotal = 0;
            long chunkIndex = 0;

            try
            {
                while (true)
                {
                    var read = await src.ReadAtLeastAsync(plainBuf.AsMemory(0, _chunkSize), _chunkSize,
                        throwOnEndOfStream: false, ct);
                    if (read == 0) break;

                    sha.AppendData(plainBuf.AsSpan(0, read));

                    EncryptionEnvelope.FillNonce(nonce, chunkIndex);
                    EncryptionEnvelope.FillAad(aad, chunkIndex);
                    gcm.Encrypt(nonce, plainBuf.AsSpan(0, read), cipherBuf.AsSpan(0, read), tag, aad);

                    BinaryPrimitives.WriteUInt32LittleEndian(lenPrefix, (uint)read);
                    await dst.WriteAsync(lenPrefix, ct);
                    await dst.WriteAsync(cipherBuf.AsMemory(0, read), ct);
                    await dst.WriteAsync(tag, ct);

                    plaintextTotal += read;
                    chunkIndex++;

                    if (read < _chunkSize) break;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(plainBuf, clearArray: true);
                ArrayPool<byte>.Shared.Return(cipherBuf);
            }

            var trailer = new byte[EncryptionEnvelope.TrailerSize];
            EncryptionEnvelope.WriteTrailer(trailer, (uint)chunkIndex);
            await dst.WriteAsync(trailer, ct);

            var digest = sha.GetHashAndReset();
            EncryptionEnvelope.WriteHeader(header, new EncryptionEnvelope.Header(
                EncryptionEnvelope.Version, EncryptionEnvelope.WrapAlgoRsaOaepSha256,
                _chunkSize, plaintextTotal, digest, wrappedKey));
            dst.Position = 0;
            await dst.WriteAsync(header, ct);
            await dst.FlushAsync(ct);

            return new EncryptionResult(
                PlaintextSize: plaintextTotal,
                EncryptedSize: dst.Length,
                PlaintextSha256Hex: Convert.ToHexStringLower(digest),
                WrappedKeyBase64: Convert.ToBase64String(wrappedKey),
                ChunkSize: _chunkSize,
                ChunkCount: chunkIndex,
                Version: EncryptionEnvelope.Version,
                KeyId: _keyWrap.KeyId);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    public async Task DecryptAsync(string encPath, Stream destination, CancellationToken ct)
    {
        await using var src = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            FileBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

        var headerBytes = new byte[EncryptionEnvelope.HeaderSize];
        await src.ReadExactlyAsync(headerBytes, ct);
        var header = EncryptionEnvelope.ReadHeader(headerBytes);

        if (header.Version != EncryptionEnvelope.Version)
            throw new InvalidDataException($"versi amplop tidak didukung: {header.Version}");
        if (header.ChunkSize <= 0)
            throw new InvalidDataException("chunkSize amplop tidak valid");

        var dek = _keyWrap.UnwrapKey(header.WrappedKey);
        try
        {
            using var gcm = new AesGcm(dek, EncryptionEnvelope.TagSize);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var expectedChunks = header.PlaintextLength == 0
                ? 0
                : (header.PlaintextLength + header.ChunkSize - 1) / header.ChunkSize;

            var cipherBuf = ArrayPool<byte>.Shared.Rent(header.ChunkSize);
            var plainBuf = ArrayPool<byte>.Shared.Rent(header.ChunkSize);
            var nonce = new byte[EncryptionEnvelope.NonceSize];
            var aad = new byte[EncryptionEnvelope.AadSize];
            var tag = new byte[EncryptionEnvelope.TagSize];
            var lenPrefix = new byte[4];

            try
            {
                for (long i = 0; i < expectedChunks; i++)
                {
                    await src.ReadExactlyAsync(lenPrefix, ct);
                    var ctLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(lenPrefix);
                    if (ctLen <= 0 || ctLen > header.ChunkSize)
                        throw new InvalidDataException($"panjang chunk {i} tidak valid: {ctLen}");

                    await src.ReadExactlyAsync(cipherBuf.AsMemory(0, ctLen), ct);
                    await src.ReadExactlyAsync(tag, ct);

                    EncryptionEnvelope.FillNonce(nonce, i);
                    EncryptionEnvelope.FillAad(aad, i);
                    gcm.Decrypt(nonce, cipherBuf.AsSpan(0, ctLen), tag, plainBuf.AsSpan(0, ctLen), aad);

                    sha.AppendData(plainBuf.AsSpan(0, ctLen));
                    await destination.WriteAsync(plainBuf.AsMemory(0, ctLen), ct);
                }

                var trailer = new byte[EncryptionEnvelope.TrailerSize];
                await src.ReadExactlyAsync(trailer, ct);
                var chunkCount = EncryptionEnvelope.ReadTrailer(trailer);
                if (chunkCount != expectedChunks)
                    throw new InvalidDataException($"chunkCount trailer ({chunkCount}) != harapan ({expectedChunks}) — file terpotong");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(cipherBuf);
                ArrayPool<byte>.Shared.Return(plainBuf, clearArray: true);
            }

            var digest = sha.GetHashAndReset();
            if (!CryptographicOperations.FixedTimeEquals(digest, header.PlaintextSha256))
                throw new CryptographicException("hash plaintext tidak cocok dengan header amplop");

            await destination.FlushAsync(ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }
}
