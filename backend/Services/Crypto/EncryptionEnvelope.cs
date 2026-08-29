using System.Buffers.Binary;
using System.Text;

namespace backend.Services.Crypto;

/// <summary>
/// Layout amplop file terenkripsi (.enc):
///
/// HEADER (311 byte, fixed):
///   magic            7B   "GCSENC1"
///   version          1B
///   wrapAlgo         1B   1 = RSA-OAEP-SHA256
///   chunkSize        4B   uint32 LE (byte plaintext per chunk)
///   plaintextLen     8B   int64  LE
///   plaintextSha256  32B
///   wrappedKeyLen    2B   uint16 LE
///   wrappedKey       256B (slot tetap RSA-2048; panjang efektif = wrappedKeyLen)
///
/// PER CHUNK (berulang):
///   ctLen            4B   uint32 LE
///   ciphertext       ctLen B
///   tag              16B  (AES-GCM auth tag)
///   nonce  = 4B nol || chunkIndex (8B BE)      -> tidak ditulis, diturunkan
///   aad    = magic(7) || version(1) || chunkIndex(8B BE)
///
/// TRAILER (8 byte):
///   magic            4B   "GEND"
///   chunkCount       4B   uint32 LE
/// </summary>
public static class EncryptionEnvelope
{
    public static readonly byte[] Magic = Encoding.ASCII.GetBytes("GCSENC1");
    public static readonly byte[] TrailerMagic = Encoding.ASCII.GetBytes("GEND");

    public const byte Version = 1;
    public const byte WrapAlgoRsaOaepSha256 = 1;

    public const int HeaderSize = 311;
    public const int WrappedKeySlot = 256;
    public const int TagSize = 16;
    public const int NonceSize = 12;
    public const int TrailerSize = 8;
    public const int AadSize = 16;

    public readonly record struct Header(
        byte Version,
        byte WrapAlgo,
        int ChunkSize,
        long PlaintextLength,
        byte[] PlaintextSha256,
        byte[] WrappedKey);

    public static void WriteHeader(Span<byte> dst, in Header h)
    {
        if (dst.Length < HeaderSize) throw new ArgumentException("buffer header terlalu kecil");
        dst[..HeaderSize].Clear();

        var o = 0;
        Magic.CopyTo(dst[o..]); o += Magic.Length;      // 7
        dst[o++] = h.Version;                            // 1
        dst[o++] = h.WrapAlgo;                           // 1
        BinaryPrimitives.WriteUInt32LittleEndian(dst[o..], (uint)h.ChunkSize); o += 4;
        BinaryPrimitives.WriteInt64LittleEndian(dst[o..], h.PlaintextLength); o += 8;
        h.PlaintextSha256.CopyTo(dst[o..]); o += 32;
        BinaryPrimitives.WriteUInt16LittleEndian(dst[o..], (ushort)h.WrappedKey.Length); o += 2;
        h.WrappedKey.CopyTo(dst[o..]);
    }

    public static Header ReadHeader(ReadOnlySpan<byte> src)
    {
        if (src.Length < HeaderSize) throw new InvalidDataException("header tidak lengkap");
        if (!src[..Magic.Length].SequenceEqual(Magic)) throw new InvalidDataException("magic amplop tidak cocok");

        var o = Magic.Length;
        var version = src[o++];
        var wrapAlgo = src[o++];
        var chunkSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(src[o..]); o += 4;
        var plaintextLen = BinaryPrimitives.ReadInt64LittleEndian(src[o..]); o += 8;
        var sha = src.Slice(o, 32).ToArray(); o += 32;
        var wkLen = BinaryPrimitives.ReadUInt16LittleEndian(src[o..]); o += 2;
        var wrappedKey = src.Slice(o, wkLen).ToArray();

        return new Header(version, wrapAlgo, chunkSize, plaintextLen, sha, wrappedKey);
    }

    public static void WriteTrailer(Span<byte> dst, uint chunkCount)
    {
        TrailerMagic.CopyTo(dst);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[TrailerMagic.Length..], chunkCount);
    }

    public static uint ReadTrailer(ReadOnlySpan<byte> src)
    {
        if (src.Length < TrailerSize || !src[..TrailerMagic.Length].SequenceEqual(TrailerMagic))
            throw new InvalidDataException("trailer amplop rusak / file terpotong");
        return BinaryPrimitives.ReadUInt32LittleEndian(src[TrailerMagic.Length..]);
    }

    public static void FillNonce(Span<byte> nonce, long chunkIndex)
    {
        nonce[..NonceSize].Clear();
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], chunkIndex);
    }

    public static void FillAad(Span<byte> aad, long chunkIndex)
    {
        Magic.CopyTo(aad);              // 7
        aad[7] = Version;               // 1
        BinaryPrimitives.WriteInt64BigEndian(aad[8..], chunkIndex); // 8
    }
}
