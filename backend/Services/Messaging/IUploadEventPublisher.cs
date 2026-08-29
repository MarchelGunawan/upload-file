namespace backend.Services.Messaging;

public interface IUploadEventPublisher
{
    /// <summary>Fire-and-forget. Kegagalan publish tidak boleh menggagalkan upload.</summary>
    Task PublishAsync(UploadEvent evt, CancellationToken ct = default);
}
