namespace backend.Configuration;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Uri { get; set; } = "amqp://guest:guest@localhost:5672";
    public string Exchange { get; set; } = "uploads";
    public string ExchangeType { get; set; } = "topic";

    /// <summary>
    /// Routing key yang dipakai bridge progress (RabbitMQ → SignalR) untuk bind queue-nya
    /// ke exchange. Default menangkap semua status (<c>upload.encrypting</c>, <c>upload.uploading</c>, dst.).
    /// </summary>
    public string ProgressBindingKey { get; set; } = "upload.*";
}
