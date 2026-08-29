using backend.Configuration;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace backend.Services.Messaging;

/// <summary>
/// Singleton: memelihara satu koneksi + satu channel publish. Dibuat lazy dan
/// dibangun ulang bila tertutup. Semua akses channel diserialisasi lewat semaphore
/// (channel RabbitMQ tidak thread-safe).
/// </summary>
public sealed class RabbitMqConnection : IAsyncDisposable
{
    private readonly RabbitMqOptions _opt;
    private readonly ILogger<RabbitMqConnection> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IConnection? _connection;
    private IChannel? _channel;
    private bool _topologyReady;

    public string Exchange => _opt.Exchange;

    public RabbitMqConnection(IOptions<RabbitMqOptions> options, ILogger<RabbitMqConnection> logger)
    {
        _opt = options.Value;
        _logger = logger;
    }

    /// <summary>Jalankan aksi dengan channel yang siap. Return false bila messaging sedang tidak tersedia.</summary>
    public async Task<bool> TryUseChannelAsync(Func<IChannel, string, Task> action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var channel = await EnsureChannelAsync(ct);
            await action(channel, _opt.Exchange);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Publish RabbitMQ gagal — event dilewati (source of truth tetap Postgres).");
            await ResetAsync();
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IChannel> EnsureChannelAsync(CancellationToken ct)
    {
        if (_connection is not { IsOpen: true })
        {
            var factory = new ConnectionFactory
            {
                Uri = new Uri(_opt.Uri),
                AutomaticRecoveryEnabled = true,
                ClientProvidedName = "gcs-upload-publisher"
            };
            _connection = await factory.CreateConnectionAsync(ct);
            _channel = null;
            _topologyReady = false;
        }

        if (_channel is not { IsOpen: true })
        {
            _channel = await _connection.CreateChannelAsync(cancellationToken: ct);
            _topologyReady = false;
        }

        if (!_topologyReady)
        {
            await _channel.ExchangeDeclareAsync(
                _opt.Exchange, _opt.ExchangeType, durable: true, autoDelete: false, cancellationToken: ct);
            _topologyReady = true;
        }

        return _channel;
    }

    private async Task ResetAsync()
    {
        _topologyReady = false;
        try { if (_channel is not null) await _channel.DisposeAsync(); } catch { /* ignore */ }
        _channel = null;
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_channel is not null) await _channel.DisposeAsync(); } catch { /* ignore */ }
        try { if (_connection is not null) await _connection.DisposeAsync(); } catch { /* ignore */ }
        _gate.Dispose();
    }
}
