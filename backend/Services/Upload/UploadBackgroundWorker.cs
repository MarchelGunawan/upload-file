using System.Collections.Concurrent;
using backend.Configuration;
using Microsoft.Extensions.Options;

namespace backend.Services.Upload;

/// <summary>Konsumsi antrian uploadId dan proses dengan paralelisme terbatas.</summary>
public sealed class UploadBackgroundWorker : BackgroundService
{
    private readonly UploadJobQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UploadBackgroundWorker> _logger;
    private readonly SemaphoreSlim _slots;

    public UploadBackgroundWorker(
        UploadJobQueue queue,
        IServiceScopeFactory scopeFactory,
        IOptions<UploadOptions> options,
        ILogger<UploadBackgroundWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _slots = new SemaphoreSlim(Math.Max(1, options.Value.MaxParallelFiles));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var running = new ConcurrentDictionary<Task, byte>();
        try
        {
            await foreach (var uploadId in _queue.DequeueAllAsync(stoppingToken))
            {
                await _slots.WaitAsync(stoppingToken);
                var task = Task.Run(() => ProcessOneAsync(uploadId, stoppingToken), stoppingToken);
                running.TryAdd(task, 0);
                _ = task.ContinueWith(t =>
                {
                    running.TryRemove(t, out _);
                    _slots.Release();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await Task.WhenAll(running.Keys);
    }

    private async Task ProcessOneAsync(Guid uploadId, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<UploadProcessingService>();
            var outcome = await service.ProcessAsync(uploadId, ct);

            if (outcome == UploadOutcome.Retriable && !ct.IsCancellationRequested)
                _ = RequeueAfterDelayAsync(uploadId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Kesalahan tak terduga saat memproses {UploadId}", uploadId);
        }
    }

    private async Task RequeueAfterDelayAsync(Guid uploadId)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            await _queue.EnqueueAsync(uploadId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gagal re-enqueue {UploadId} untuk retry", uploadId);
        }
    }
}
