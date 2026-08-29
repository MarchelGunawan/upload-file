using backend.Contracts;
using backend.Services.Upload;
using Microsoft.AspNetCore.SignalR;

namespace backend.Hubs;

/// <summary>
/// Hub progress upload. Klien memanggil <see cref="SubscribeBatch"/> dengan batchId yang
/// didapat dari <c>POST /api/uploads</c>, lalu menerima event <c>uploadProgress</c>
/// (<see cref="UploadProgressNotification"/>) untuk tiap file dalam batch itu.
///
/// Pipeline upload sendiri tidak tahu-menahu soal Hub: ia publish ke RabbitMQ seperti biasa,
/// <c>UploadEventConsumer</c> yang menjembatani RabbitMQ → SignalR.
/// </summary>
public sealed class UploadProgressHub : Hub
{
    public const string Path = "/hubs/uploads";

    /// <summary>Nama grup SignalR per batch. Satu koneksi bisa ikut banyak grup (banyak batch).</summary>
    public static string BatchGroup(Guid batchId) => $"batch:{batchId:N}";

    private readonly UploadStatusQuery _status;

    public UploadProgressHub(UploadStatusQuery status) => _status = status;

    /// <summary>
    /// Ikut mendengarkan progress satu batch. Masuk grup dulu (supaya tak ada event yang
    /// lolos di antara baca snapshot dan mulai dengar), lalu kembalikan snapshot Postgres.
    /// Mengembalikan <c>null</c> bila batch belum tercatat.
    /// </summary>
    public async Task<BatchStatusResponse?> SubscribeBatch(Guid batchId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, BatchGroup(batchId), Context.ConnectionAborted);
        return await _status.GetBatchAsync(batchId, Context.ConnectionAborted);
    }

    public Task UnsubscribeBatch(Guid batchId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, BatchGroup(batchId), Context.ConnectionAborted);
}
