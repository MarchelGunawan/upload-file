using System.Threading.Channels;

namespace backend.Services.Upload;

/// <summary>Antrian in-process uploadId yang menunggu diproses background worker.</summary>
public sealed class UploadJobQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
    });

    public ValueTask EnqueueAsync(Guid uploadId, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(uploadId, ct);

    public IAsyncEnumerable<Guid> DequeueAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}
