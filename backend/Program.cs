using backend.Data;
using backend.Hubs;
using backend.Infrastructure;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddBackendServices(builder.Configuration);

builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = long.MaxValue;
    o.ValueLengthLimit = int.MaxValue;
    o.MemoryBufferThreshold = 1 << 20;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = null);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
}

// Di belakang reverse proxy / kontainer HTTP-only (mis. docker-compose) matikan redirect HTTPS.
if (!builder.Configuration.GetValue<bool>("DisableHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

app.MapControllers();

// WebSocket sengaja dimatikan: proxy frontend (hooks.server.ts / Vite) hanya meneruskan
// HTTP biasa, tidak meng-upgrade WS. SSE + long polling cukup untuk progress bar.
app.MapHub<UploadProgressHub>(UploadProgressHub.Path, o =>
{
    o.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
