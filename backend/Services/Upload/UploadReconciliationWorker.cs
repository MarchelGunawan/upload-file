using backend.Repositories;

namespace backend.Services.Upload;

/// <summary>
/// Saat startup: temukan job yang tertinggal di state non-terminal (mis. proses mati di tengah)
/// dan masukkan lagi ke antrian. Aman karena pipeline idempoten.
/// </summary>
public sealed class UploadReconciliationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly UploadJobQueue _queue;
    private readonly ILogger<UploadReconciliationWorker> _logger;

    public UploadReconciliationWorker(
        IServiceScopeFactory scopeFactory,
        UploadJobQueue queue,
        ILogger<UploadReconciliationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IUploadJobRepository>();
            var pending = await repo.GetNonTerminalAsync(stoppingToken);

            foreach (var job in pending)
                await _queue.EnqueueAsync(job.Id, stoppingToken);

            if (pending.Count > 0)
                _logger.LogInformation("Rekonsiliasi: {Count} upload job dilanjutkan setelah restart.", pending.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rekonsiliasi upload job gagal.");
        }
    }
}
