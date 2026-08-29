using System.Text.Json;
using backend.Configuration;
using backend.Hubs;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace backend.Services.Messaging;

/// <summary>
/// Bridge "HUB": subscribe ke exchange <c>uploads</c> di RabbitMQ lalu teruskan tiap
/// <see cref="UploadEvent"/> ke klien SignalR lewat <see cref="IUploadProgressNotifier"/>.
///
/// Queue-nya server-named + exclusive + auto-delete: tiap instance backend dapat salinan
/// semua event dan mendorongnya ke koneksi SignalR miliknya sendiri (fan-out gratis via
/// RabbitMQ, tanpa backplane). Event = cache tampilan — kehilangan pesan ditutup snapshot
/// Postgres saat <c>SubscribeBatch</c> + polling fallback di frontend.
/// </summary>
public sealed class UploadEventConsumer : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly RabbitMqOptions _opt;
    private readonly IUploadProgressNotifier _notifier;
    private readonly ILogger<UploadEventConsumer> _logger;

    public UploadEventConsumer(
        IOptions<RabbitMqOptions> options,
        IUploadProgressNotifier notifier,
        ILogger<UploadEventConsumer> logger)
    {
        _opt = options.Value;
        _notifier = notifier;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Bridge progress RabbitMQ→SignalR terputus — mencoba lagi dalam {Delay}s.",
                    ReconnectDelay.TotalSeconds);
                try { await Task.Delay(ReconnectDelay, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(_opt.Uri),
            // Reconnect diurus loop di ExecuteAsync (butuh re-declare queue exclusive + binding).
            AutomaticRecoveryEnabled = false,
            ClientProvidedName = "gcs-progress-bridge",
        };

        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        await channel.ExchangeDeclareAsync(
            _opt.Exchange, _opt.ExchangeType, durable: true, autoDelete: false, cancellationToken: ct);

        var queue = await channel.QueueDeclareAsync(
            queue: string.Empty, durable: false, exclusive: true, autoDelete: true, cancellationToken: ct);

        await channel.QueueBindAsync(queue.QueueName, _opt.Exchange, _opt.ProgressBindingKey, cancellationToken: ct);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 50, global: false, cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, ea) => HandleAsync(ea, ct);

        await channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer: consumer, cancellationToken: ct);

        _logger.LogInformation(
            "Bridge progress aktif — queue '{Queue}' ← exchange '{Exchange}' (key '{Key}').",
            queue.QueueName, _opt.Exchange, _opt.ProgressBindingKey);

        // Tetap hidup sampai dibatalkan (shutdown) atau koneksi tumbang → memicu reconnect.
        while (!ct.IsCancellationRequested && connection.IsOpen)
            await Task.Delay(TimeSpan.FromSeconds(5), ct);

        if (!connection.IsOpen)
            throw new IOException("Koneksi RabbitMQ untuk bridge progress tertutup.");
    }

    private async Task HandleAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        UploadEvent? evt;
        try
        {
            // Body hanya valid selama handler ini — deserialize sinkron sebelum await.
            evt = JsonSerializer.Deserialize<UploadEvent>(ea.Body.Span, Json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Event progress tidak bisa dibaca — dilewati.");
            return;
        }

        if (evt is null) return;

        try
        {
            await _notifier.NotifyAsync(evt, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // shutdown — abaikan
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Gagal teruskan progress {UploadId} ke SignalR — dilewati (source of truth tetap Postgres).",
                evt.UploadId);
        }
    }
}
