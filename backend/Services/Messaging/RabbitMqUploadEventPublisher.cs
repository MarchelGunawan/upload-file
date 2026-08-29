using System.Text.Json;
using RabbitMQ.Client;

namespace backend.Services.Messaging;

public sealed class RabbitMqUploadEventPublisher : IUploadEventPublisher
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RabbitMqConnection _connection;

    public RabbitMqUploadEventPublisher(RabbitMqConnection connection) => _connection = connection;

    public Task PublishAsync(UploadEvent evt, CancellationToken ct = default)
    {
        var routingKey = $"upload.{evt.Status.ToLowerInvariant()}";
        var body = JsonSerializer.SerializeToUtf8Bytes(evt, Json);

        return _connection.TryUseChannelAsync(async (channel, exchange) =>
        {
            var props = new BasicProperties
            {
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Transient, // cache tampilan
                MessageId = Guid.NewGuid().ToString("N"),
                CorrelationId = evt.UploadId.ToString(),
                Timestamp = new AmqpTimestamp(evt.Timestamp.ToUnixTimeSeconds()),
            };

            await channel.BasicPublishAsync(
                exchange, routingKey, mandatory: false, basicProperties: props, body: body, cancellationToken: ct);
        }, ct);
    }
}
