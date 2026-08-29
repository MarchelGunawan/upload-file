using backend.Contracts;
using backend.Services.Messaging;
using Microsoft.AspNetCore.SignalR;

namespace backend.Hubs;

/// <summary>
/// Meneruskan <see cref="UploadEvent"/> dari RabbitMQ ke klien SignalR yang sudah
/// <c>SubscribeBatch</c> pada batch terkait, sebagai event <c>uploadProgress</c>.
/// </summary>
public sealed class SignalRUploadProgressNotifier : IUploadProgressNotifier
{
    /// <summary>Nama method yang dipanggil di sisi klien.</summary>
    public const string ClientMethod = "uploadProgress";

    private readonly IHubContext<UploadProgressHub> _hub;

    public SignalRUploadProgressNotifier(IHubContext<UploadProgressHub> hub) => _hub = hub;

    public Task NotifyAsync(UploadEvent evt, CancellationToken ct = default)
    {
        var payload = new UploadProgressNotification(
            evt.UploadId,
            evt.BatchId,
            evt.FileName,
            evt.Status,
            evt.Progress,
            evt.BytesUploaded,
            evt.TotalBytes,
            evt.MetaDataId,
            evt.StorageUrl,
            evt.Error,
            evt.Attempt,
            evt.Timestamp);

        return _hub.Clients
            .Group(UploadProgressHub.BatchGroup(evt.BatchId))
            .SendAsync(ClientMethod, payload, ct);
    }
}
