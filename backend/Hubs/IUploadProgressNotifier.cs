using backend.Services.Messaging;

namespace backend.Hubs;

/// <summary>
/// Seam antara bridge RabbitMQ (<c>UploadEventConsumer</c>) dan SignalR. Membuat
/// consumer tidak bergantung langsung ke <c>IHubContext</c> dan gampang di-test / diganti.
/// </summary>
public interface IUploadProgressNotifier
{
    /// <summary>Fire-and-forget. Kegagalan kirim tidak boleh menghentikan bridge.</summary>
    Task NotifyAsync(UploadEvent evt, CancellationToken ct = default);
}
