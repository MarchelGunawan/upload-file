using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using backend.Configuration;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace backend.Services.Storage;

public sealed class GcsResumableUploader : IGcsUploader
{
    public const string HttpClientName = "gcs";
    private const long QuantumBytes = 256 * 1024;
    private const int StatusResumeIncomplete = 308;

    private readonly IHttpClientFactory _httpFactory;
    private readonly StorageOptions _opt;
    private readonly ILogger<GcsResumableUploader> _logger;
    private readonly bool _useEmulator;
    private readonly string _baseUrl;
    private readonly Lazy<ITokenAccess?> _credential;

    public GcsResumableUploader(
        IHttpClientFactory httpFactory,
        IOptions<StorageOptions> options,
        IHostEnvironment env,
        ILogger<GcsResumableUploader> logger)
    {
        _httpFactory = httpFactory;
        _opt = options.Value;
        _logger = logger;
        _useEmulator = !string.IsNullOrWhiteSpace(_opt.EmulatorHost);
        _baseUrl = (_useEmulator ? _opt.EmulatorHost! : "https://storage.googleapis.com").TrimEnd('/');

        _credential = new Lazy<ITokenAccess?>(() =>
        {
            if (_useEmulator) return null;
            var path = Path.IsPathRooted(_opt.CredentialsPath)
                ? _opt.CredentialsPath
                : Path.Combine(env.ContentRootPath, _opt.CredentialsPath);
            using var stream = File.OpenRead(path);
#pragma warning disable CS0618 // FromStream(Stream) tidak membaca dari path — risiko yang disebut deprecation tidak berlaku di sini
            return GoogleCredential.FromStream(stream)
                .CreateScoped("https://www.googleapis.com/auth/devstorage.read_write");
#pragma warning restore CS0618
        });

        if (_opt.ResumableChunkSize % QuantumBytes != 0)
            throw new ArgumentException("Storage:ResumableChunkSize wajib kelipatan 256 KiB", nameof(options));
    }

    public string BuildObjectName(Guid uploadId, string originalFileName)
    {
        var ext = Path.GetExtension(originalFileName);
        var prefix = string.IsNullOrWhiteSpace(_opt.ObjectPrefix) ? "" : _opt.ObjectPrefix.Trim('/') + "/";
        return $"{prefix}{uploadId:N}{ext}.enc";
    }

    public string BuildStorageUrl(string objectName) => $"{_baseUrl}/{_opt.Bucket}/{objectName}";

    public async Task<string> InitiateSessionAsync(
        string objectName, string contentType, long totalSize,
        IReadOnlyDictionary<string, string>? customMetadata, CancellationToken ct)
    {
        var url = $"{_baseUrl}/upload/storage/v1/b/{Uri.EscapeDataString(_opt.Bucket)}/o" +
                  $"?uploadType=resumable&name={Uri.EscapeDataString(objectName)}";

        var body = JsonSerializer.Serialize(new
        {
            name = objectName,
            contentType,
            metadata = customMetadata ?? new Dictionary<string, string>()
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("X-Upload-Content-Type", contentType);
        req.Headers.TryAddWithoutValidation("X-Upload-Content-Length", totalSize.ToString());
        await AuthorizeAsync(req, ct);

        using var client = _httpFactory.CreateClient(HttpClientName);
        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw await GcsException(resp, "initiate resumable session", ct);

        var location = resp.Headers.Location?.ToString()
            ?? (resp.Headers.TryGetValues("Location", out var v) ? v.FirstOrDefault() : null);
        if (string.IsNullOrEmpty(location))
            throw new InvalidOperationException("GCS tidak mengembalikan session URI (header Location).");

        return location;
    }

    public async Task<long> QueryOffsetAsync(string sessionUri, long totalSize, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, sessionUri)
        {
            Content = new ByteArrayContent([])
        };
        req.Content.Headers.ContentRange = new ContentRangeHeaderValue(totalSize) { Unit = "bytes" };
        await AuthorizeAsync(req, ct);

        using var client = _httpFactory.CreateClient(HttpClientName);
        using var resp = await client.SendAsync(req, ct);

        if (resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
            return totalSize; // sudah selesai

        if ((int)resp.StatusCode == StatusResumeIncomplete)
            return ParseCommittedFromRange(resp);

        throw await GcsException(resp, "query resumable offset", ct);
    }

    public async Task<GcsChunkResult> UploadChunkAsync(
        string sessionUri, ReadOnlyMemory<byte> chunk, long offset, long totalSize, CancellationToken ct)
    {
        if (chunk.Length == 0) throw new ArgumentException("chunk kosong", nameof(chunk));
        var end = offset + chunk.Length - 1;
        var isLast = end == totalSize - 1;
        if (!isLast && chunk.Length % QuantumBytes != 0)
            throw new ArgumentException("chunk non-terakhir wajib kelipatan 256 KiB", nameof(chunk));

        using var req = new HttpRequestMessage(HttpMethod.Put, sessionUri)
        {
            Content = new ReadOnlyMemoryContent(chunk)
        };
        req.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, end, totalSize) { Unit = "bytes" };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await AuthorizeAsync(req, ct);

        using var client = _httpFactory.CreateClient(HttpClientName);
        using var resp = await client.SendAsync(req, ct);

        if (resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
            return new GcsChunkResult(Completed: true, CommittedOffset: totalSize);

        if ((int)resp.StatusCode == StatusResumeIncomplete)
            return new GcsChunkResult(Completed: false, CommittedOffset: ParseCommittedFromRange(resp));

        throw await GcsException(resp, $"upload chunk offset={offset}", ct);
    }

    public async Task DownloadToFileAsync(string objectName, string destPath, CancellationToken ct)
    {
        var url = $"{_baseUrl}/storage/v1/b/{Uri.EscapeDataString(_opt.Bucket)}/o/{Uri.EscapeDataString(objectName)}?alt=media";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        await AuthorizeAsync(req, ct);

        using var client = _httpFactory.CreateClient(HttpClientName);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw await GcsException(resp, $"download objek {objectName}", ct);

        await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None,
            1 << 20, FileOptions.Asynchronous);
        await resp.Content.CopyToAsync(dst, ct);
    }

    private static long ParseCommittedFromRange(HttpResponseMessage resp)
    {
        // "Range: bytes=0-{last}" -> committed = last + 1. Tanpa header = belum ada byte diterima.
        if (!resp.Headers.TryGetValues("Range", out var values)) return 0;
        var raw = values.FirstOrDefault();
        var dash = raw?.LastIndexOf('-') ?? -1;
        if (dash < 0 || !long.TryParse(raw!.AsSpan(dash + 1), out var last)) return 0;
        return last + 1;
    }

    private async Task AuthorizeAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (_credential.Value is null) return;
        var token = await _credential.Value.GetAccessTokenForRequestAsync(cancellationToken: ct);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static async Task<Exception> GcsException(HttpResponseMessage resp, string op, CancellationToken ct)
    {
        var payload = await resp.Content.ReadAsStringAsync(ct);
        return new HttpRequestException($"GCS gagal {op}: {(int)resp.StatusCode} {resp.ReasonPhrase} — {payload}");
    }
}
