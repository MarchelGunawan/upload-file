using System.Security.Cryptography;
using backend.Configuration;
using Microsoft.Extensions.Options;

namespace backend.Services.Crypto;

public sealed class RsaKeyWrapService : IKeyWrapService, IDisposable
{
    private static readonly RSAEncryptionPadding Padding = RSAEncryptionPadding.OaepSHA256;

    private readonly RSA _public;
    private readonly Lazy<RSA> _private;

    public string KeyId { get; }

    public RsaKeyWrapService(IOptions<EncryptionOptions> options, IHostEnvironment env)
    {
        var opt = options.Value;
        KeyId = opt.KeyId;

        var publicPath = Resolve(env, opt.PublicKeyPath);
        _public = RSA.Create();
        _public.ImportFromPem(File.ReadAllText(publicPath));

        var privatePath = Resolve(env, opt.PrivateKeyPath);
        _private = new Lazy<RSA>(() =>
        {
            if (!File.Exists(privatePath))
                throw new FileNotFoundException($"private key tidak ditemukan: {privatePath}");
            var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(privatePath));
            return rsa;
        });
    }

    public byte[] WrapKey(ReadOnlySpan<byte> dek) => _public.Encrypt(dek.ToArray(), Padding);

    public byte[] UnwrapKey(byte[] wrappedKey) => _private.Value.Decrypt(wrappedKey, Padding);

    private static string Resolve(IHostEnvironment env, string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(env.ContentRootPath, path);

    public void Dispose()
    {
        _public.Dispose();
        if (_private.IsValueCreated) _private.Value.Dispose();
    }
}
