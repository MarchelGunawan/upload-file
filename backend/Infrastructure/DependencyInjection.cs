using backend.Configuration;
using backend.Data;
using backend.Hubs;
using backend.Repositories;
using backend.Services.Crypto;
using backend.Services.Messaging;
using backend.Services.Storage;
using backend.Services.Upload;
using Microsoft.EntityFrameworkCore;

namespace backend.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBackendServices(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<EncryptionOptions>().Bind(config.GetSection(EncryptionOptions.SectionName)).ValidateOnStart();
        services.AddOptions<StorageOptions>().Bind(config.GetSection(StorageOptions.SectionName)).ValidateOnStart();
        services.AddOptions<RabbitMqOptions>().Bind(config.GetSection(RabbitMqOptions.SectionName)).ValidateOnStart();
        services.AddOptions<UploadOptions>().Bind(config.GetSection(UploadOptions.SectionName)).ValidateOnStart();

        services.AddDbContext<AppDbContext>(o =>
            o.UseNpgsql(config.GetConnectionString("DefaultConnection")));

        services.AddScoped<IMetaDataRepository, MetaDataRepository>();
        services.AddScoped<IUploadJobRepository, UploadJobRepository>();
        services.AddScoped<UploadStatusQuery>();

        services.AddSingleton<IKeyWrapService, RsaKeyWrapService>();
        services.AddSingleton<IFileEncryptionService, AesGcmFileEncryptionService>();

        services.AddHttpClient(GcsResumableUploader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<IGcsUploader, GcsResumableUploader>();

        services.AddSingleton<RabbitMqConnection>();
        services.AddSingleton<IUploadEventPublisher, RabbitMqUploadEventPublisher>();

        // Progress realtime: Hub SignalR + bridge yang consume RabbitMQ dan mendorong ke Hub.
        services.AddSignalR();
        services.AddSingleton<IUploadProgressNotifier, SignalRUploadProgressNotifier>();
        services.AddHostedService<UploadEventConsumer>();

        services.AddSingleton<UploadJobQueue>();
        services.AddScoped<UploadProcessingService>();
        services.AddScoped<IUploadIngestService, UploadIngestService>();
        services.AddHostedService<UploadBackgroundWorker>();
        services.AddHostedService<UploadReconciliationWorker>();

        return services;
    }
}
