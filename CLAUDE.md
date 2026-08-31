# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

> Catatan bahasa: dokumen ini ditulis dalam Bahasa Indonesia atas permintaan pemilik repo.

## Status repo saat ini

Pipeline upload end-to-end **sudah diimplementasikan** dan terbukti jalan lawan infra lokal
(Postgres + RabbitMQ + fake-gcs-server): ingest batch → enkripsi AES-256-GCM streaming per file
(DEK acak per file, di-wrap RSA-OAEP dengan `Secret-Key/public_key_8_2026.pem`) → persist `MetaData`
+ `UploadJob` ke Postgres → resumable upload ke GCS → event progress ke RabbitMQ → finalisasi.
Round-trip (upload lalu `GET /api/files/{id}/download`) menghasilkan byte identik.

Peta kode:

- [backend/Program.cs](backend/Program.cs) — controllers + `AddBackendServices` + `db.Database.Migrate()` saat start.
- [backend/Controllers/UploadController.cs](backend/Controllers/UploadController.cs) — `POST /api/uploads`, `GET /api/uploads/{id}`, `GET /api/uploads/batch/{batchId}`, `POST /api/uploads/{id}/retry`.
- [backend/Controllers/FilesController.cs](backend/Controllers/FilesController.cs) — `GET /api/files/{id}/download` (unwrap DEK pakai private key + dekripsi + verifikasi hash).
- [backend/Services/Crypto/](backend/Services/Crypto/) — `RsaKeyWrapService` (wrap/unwrap DEK), `AesGcmFileEncryptionService` + `EncryptionEnvelope` (layout amplop `.enc`).
- [backend/Services/Storage/GcsResumableUploader.cs](backend/Services/Storage/GcsResumableUploader.cs) — protokol resumable GCS level-HTTP (session URI + offset dipersist, resume dari byte terakhir).
- [backend/Services/Messaging/](backend/Services/Messaging/) — `RabbitMqConnection` + `RabbitMqUploadEventPublisher` (fire-and-forget, publisher tak berubah); `UploadEventConsumer` (BackgroundService "bridge": queue exclusive/auto-delete bind ke exchange `uploads` key `upload.*` → teruskan tiap `UploadEvent` ke SignalR, reconnect-loop sendiri).
- [backend/Hubs/](backend/Hubs/) — `UploadProgressHub` (`/hubs/uploads`, transport SSE + LongPolling saja, WebSocket dimatikan karena proxy FE cuma teruskan HTTP). Method klien: `SubscribeBatch(batchId)` → masuk grup `batch:{id}` lalu balikin snapshot Postgres (`BatchStatusResponse`), `UnsubscribeBatch`. Event server→klien: `uploadProgress` (`UploadProgressNotification`). `IUploadProgressNotifier`/`SignalRUploadProgressNotifier` = seam consumer→Hub.
- [backend/Services/Upload/](backend/Services/Upload/) — `UploadIngestService`, `UploadJobQueue` (Channel), `UploadBackgroundWorker` (paralelisme terbatas), `UploadProcessingService` (orkestrasi + resume idempoten), `UploadReconciliationWorker` (lanjutkan job non-terminal saat startup), `UploadStatusQuery` (sumber tunggal bentuk snapshot status; dipakai controller REST + Hub).
- [backend/Data/](backend/Data/) — `AppDbContext`, konfigurasi entity, `AppDbContextFactory` (design-time), `Migrations/`.
- [backend/Model/UploadJob.cs](backend/Model/UploadJob.cs) — state otoritatif per file. `MetaData.FileSize` sekarang `long`.
- Config di [backend/Configuration/](backend/Configuration/) + section `Encryption` / `Storage` / `RabbitMq` / `Upload` di [backend/appsettings.json](backend/appsettings.json) (semua option di-`Bind` + `ValidateOnStart` di [backend/Infrastructure/DependencyInjection.cs](backend/Infrastructure/DependencyInjection.cs)).

Peta kode frontend (`frontend/`, SvelteKit 2 + Svelte 5 runes + Tailwind 4, adapter-node):

- [frontend/src/routes/+page.svelte](frontend/src/routes/+page.svelte) + [frontend/src/lib/components/](frontend/src/lib/components/) — `UploadForm` (pilih + validasi file), `UploadDropzone`, `ProgressDock`/`ProgressItem`/`ProgressBar` (panel progress kanan-bawah).
- [frontend/src/lib/api/uploads.ts](frontend/src/lib/api/uploads.ts) — klien REST: `createBatch` (XHR, dapat progress body klien→server), `getBatch`, `retryUpload`, `downloadUrl`.
- [frontend/src/lib/api/progressHub.ts](frontend/src/lib/api/progressHub.ts) — singleton klien SignalR (`@microsoft/signalr`), transport SSE + LongPolling, auto-reconnect.
- [frontend/src/lib/stores/uploads.svelte.ts](frontend/src/lib/stores/uploads.svelte.ts) — `UploadManager` (state `$state`): merge snapshot + event, tolak event basi via `STATUS_RANK`, hub = jalur utama, polling REST fallback, rekonsiliasi via `localStorage`.
- [frontend/src/lib/config.ts](frontend/src/lib/config.ts) — mirror batas backend (`MAX_FILES=50`, `MAX_BYTES=5 GiB`), allowlist tipe (PDF/DOCX/XLSX/JPEG), `HUB_FALLBACK_MS`, interval polling.
- [frontend/src/lib/types.ts](frontend/src/lib/types.ts) — mirror kontrak backend (`CreateBatchResult`, `BatchStatusResponse`, `UploadProgressNotification`, `UploadStatus`).
- [frontend/src/hooks.server.ts](frontend/src/hooks.server.ts) — proxy `/api` + `/hubs` → backend (produksi); [frontend/vite.config.ts](frontend/vite.config.ts) — proxy yang sama saat `vite dev` + konfigurasi adapter-node.

Bagian "Arsitektur target" di bawah tetap jadi acuan desain; deviasi yang diambil:
enkripsi ditulis ke file staging `.enc` dulu (bukan stream langsung ke GCS) supaya resume idempoten;
job dispatch masih in-process (`Channel` + `BackgroundService`), RabbitMQ khusus event progress.

Progress realtime: pipeline upload tetap publish ke RabbitMQ apa adanya; `UploadEventConsumer`
(proses backend yang sama, tapi koneksi RabbitMQ terpisah `gcs-progress-bridge`) subscribe ke
exchange lalu dorong ke browser lewat SignalR Hub. Frontend memakai Hub sebagai jalur utama,
polling `GET /api/uploads/batch/{id}` jadi fallback + rekonsiliasi. Postgres tetap source of truth.
Fan-out multi-instance: tiap instance punya queue exclusive sendiri (tak perlu backplane) — tapi
SSE/LongPolling multi-instance butuh sticky session (belum ditangani).

## Alur FE → BE (end-to-end)

```
Browser (SvelteKit)
  │  1. POST /api/uploads  multipart/form-data (field "files"[], "userId")
  ▼
SvelteKit server  (hooks.server.ts prod / vite proxy dev) — same-origin, teruskan /api & /hubs → backend:8080
  │
  ▼
UploadController.Upload → UploadIngestService.IngestAsync
  │  validasi batas → tulis tiap file ke staging {uploadId}.src → insert UploadJob (Queued) ke Postgres
  │  → UploadJobQueue.EnqueueAsync(uploadId)  (Channel in-process)
  │  ◀── 202 Accepted { batchId, items:[{uploadId,fileName,status:"queued"}] }
  ▼
UploadBackgroundWorker  (SemaphoreSlim = Upload:MaxParallelFiles)  → UploadProcessingService.ProcessAsync(uploadId)
  │  Encrypt : {src} → {enc} AES-256-GCM streaming per-chunk (DEK acak/file, wrap RSA-OAEP), SHA-256 plaintext
  │            → persist MetaData (WrapKey, FileHash, FileSize, StorageUrl, …)   status: Encrypting → Encrypted
  │  Upload  : GCS resumable — InitiateSession / QueryOffset (resume, TIDAK dari 0), loop chunk 256 KiB·kelipatan,
  │            persist GcsSessionUri + GcsCommittedOffset + Progress per chunk   status: Uploading
  │  Finalize: set StorageUrl, hapus staging .src (selalu); .enc dihapus atau     status: Completed (Progress=100)
  │            dipindah ke Upload:RetainedPath bila Upload:RetainEncryptedFile=true
  │  Gagal   : retry sampai Upload:MaxAttempts (Polly utk HTTP/IO transient) → status: Failed + LastError
  │
  │  tiap transisi → RabbitMqUploadEventPublisher.PublishAsync  (fire-and-forget, DeliveryMode.Transient)
  ▼
RabbitMQ exchange "uploads" (topic), routing key upload.<status>
  ▼
UploadEventConsumer  (BackgroundService, koneksi RabbitMQ terpisah "gcs-progress-bridge")
  │  queue exclusive/auto-delete bind key upload.*  → SignalRUploadProgressNotifier.NotifyAsync
  ▼
UploadProgressHub  (/hubs/uploads)  → Clients.Group("batch:{batchId}").SendAsync("uploadProgress", …)
  ▼
Browser: progressHub (SignalR) → UploadManager.#merge → progress bar per file + agregat
```

Langkah detail:

1. **FE — pilih & submit.** `UploadForm` → `validateFiles`/`dedupeFiles` (allowlist PDF/DOCX/XLSX/JPEG, `MAX_FILES`, `MAX_BYTES`). `uploads.submit()` bikin item sementara `tmp-<uuid>` (`phase:'sending'`) lalu `api.createBatch()` kirim `FormData` via **XHR** (`upload.onprogress` = progress byte browser→server).
2. **Proxy.** [hooks.server.ts](frontend/src/hooks.server.ts) (prod) / [vite.config.ts](frontend/vite.config.ts) (dev) meneruskan `/api/*` + `/hubs/*` ke `API_PROXY_TARGET` (default `http://backend:8080`). Body di-stream (`duplex:'half'`), respons dibungkus ulang `Headers` mutable (kalau tidak adapter-node crash `immutable`). Single-origin → tak ada CORS; `ORIGIN` compose wajib cocok URL browser (kalau tidak SvelteKit tolak multipart + SignalR `text/plain` sebagai cross-site).
3. **BE — ingest.** [UploadController](backend/Controllers/UploadController.cs) `POST /api/uploads` → [UploadIngestService](backend/Services/Upload/UploadIngestService.cs): validasi → stream tiap file ke `staging/{uploadId:N}.src` (tak dimuat ke memori) → insert `UploadJob` (`Queued`) → `SaveChanges` → `UploadJobQueue.EnqueueAsync` per file → balas **202** `UploadBatchResponse { batchId, items[] }`.
4. **FE — setelah 202.** Store tukar `tmp-id` → `uploadId` asli, set `batchId`, lalu `#track(batchId)`: simpan ke `localStorage` (`gcs:activeBatches`) + `#syncBatch`.
5. **BE — proses async per file.** [UploadBackgroundWorker](backend/Services/Upload/UploadBackgroundWorker.cs) konsumsi `Channel`, paralelisme dibatasi `Upload:MaxParallelFiles`, tiap `uploadId` → scope DI baru → [UploadProcessingService.ProcessAsync](backend/Services/Upload/UploadProcessingService.cs) — **idempoten** (cek `encReady`; resume dari offset, bukan dari 0). Outcome `Retriable` → re-enqueue setelah 5 dtk. Startup: [UploadReconciliationWorker](backend/Services/Upload/UploadReconciliationWorker.cs) re-enqueue job non-terminal.
6. **BE — enkripsi.** [AesGcmFileEncryptionService](backend/Services/Crypto/) tulis amplop [EncryptionEnvelope](backend/Services/Crypto/EncryptionEnvelope.cs) (`GCSENC1`, header 311 B: chunkSize + plaintextLen + SHA-256 + wrapped DEK 256 B; per chunk `[ctLen][ct][tag16]`, nonce & AAD diturunkan dari `chunkIndex`; trailer `GEND` + chunkCount). DEK di-wrap RSA-OAEP-SHA256 pakai `Secret-Key/public_key_8_2026.pem`. Persist `MetaData`; session GCS lama dibuang.
7. **BE — resumable upload GCS.** [GcsResumableUploader](backend/Services/Storage/GcsResumableUploader.cs) level-HTTP: `InitiateSessionAsync` (simpan `Location` = session URI) atau `QueryOffsetAsync` saat resume; loop chunk = `Storage:ResumableChunkSize` (kelipatan 256 KiB), tiap chunk `PUT` `Content-Range`, `308` → parse `Range` header untuk committed offset. Persist `GcsCommittedOffset` + `Progress` per chunk. Emulator vs GCS asli dipilih dari `Storage:EmulatorHost`.
8. **BE — event progress.** Tiap transisi (`encrypting`/`uploading`/`completed`/`failed`) → [RabbitMqUploadEventPublisher](backend/Services/Messaging/RabbitMqUploadEventPublisher.cs) publish `UploadEvent` ke exchange `uploads` key `upload.<status>`. Fire-and-forget; event `uploading` di-throttle `Upload:ProgressEventMinIntervalMs` (750 ms). Gagal publish **tidak** menggagalkan upload.
9. **BE — bridge RabbitMQ → SignalR.** [UploadEventConsumer](backend/Services/Messaging/UploadEventConsumer.cs) (koneksi `gcs-progress-bridge`, queue exclusive/auto-delete bind `upload.*`) → [SignalRUploadProgressNotifier](backend/Hubs/SignalRUploadProgressNotifier.cs) map ke `UploadProgressNotification` → kirim ke grup `batch:{batchId}` sebagai event klien `uploadProgress`.
10. **FE — konsumsi progress.** [progressHub.ts](frontend/src/lib/api/progressHub.ts): satu koneksi SignalR untuk semua batch. `#syncBatch` → `invoke('SubscribeBatch', batchId)` → masuk grup **lalu** balikin snapshot Postgres ([UploadStatusQuery](backend/Services/Upload/UploadStatusQuery.cs) → `BatchStatusResponse`). Event `uploadProgress` → [UploadManager](frontend/src/lib/stores/uploads.svelte.ts)`.#merge` (tolak event mundur/basi via `STATUS_RANK`). Hub putus > `HUB_FALLBACK_MS` → fallback polling `GET /api/uploads/batch/{batchId}` (interval beda saat tab hidden), tab kembali visible → `#resyncAll`. Semua item batch terminal → `#untrack`.
11. **FE — retry.** `POST /api/uploads/{uploadId}/retry` → controller set status `Encrypted` (kalau `.enc` masih ada) atau `Queued`, reset `AttemptCount`, `EnqueueAsync` lagi. `409` kalau status bukan `failed` (FE perlakukan sebagai no-op).
12. **Download / round-trip.** [FilesController](backend/Controllers/FilesController.cs) `GET /api/files/{uploadId}/download` (job harus `Completed`): `DownloadToFileAsync` amplop dari GCS → `DecryptAsync` (unwrap DEK pakai `private_key_8_2026.pem` + dekripsi AES-GCM + verifikasi SHA-256) → stream ke `Response.Body` dengan nama asli. FE cukup pakai `downloadUrl(uploadId)` sebagai `href`. (Sumber unduhan tetap GCS, bukan file `.enc` yang mungkin dipertahankan lewat `Upload:RetainEncryptedFile`.)

Status pipeline (enum [UploadStatus](backend/Model/Enums/UploadStatus.cs), dikirim lowercase ke FE):
`queued` → `encrypting` → `encrypted` → `uploading` → `completed` | `failed`. Terminal: `completed`, `failed`.

## Perintah

Target framework: **.NET 10** (`net10.0`), SDK 10.0.400 terpasang. Jalankan dari folder `backend/`.

```bash
dotnet restore
dotnet build
dotnet run                       # jalan di http://localhost:5111 (profil "http"), env Development
dotnet run --launch-profile https # https://localhost:7228 + http://localhost:5111
dotnet watch run                 # hot reload saat development
```

OpenAPI doc tersedia di `/openapi/v1.json` saat Development (`app.MapOpenApi()`).

### Infrastruktur lokal

```bash
docker compose up -d   # Postgres :5432 (db "GCS") + RabbitMQ :5672/:15672 (guest/guest) + fake-gcs-server :4443
```

Setelah container jalan, buat bucket emulator sekali:

```bash
curl -X POST "http://localhost:4443/storage/v1/b?project=test" -H "Content-Type: application/json" -d '{"name":"gcs-local-bucket"}'
```

Migrasi EF Core (butuh `dotnet tool install --global dotnet-ef`):

```bash
dotnet ef migrations add <Nama> -o Data/Migrations   # bikin migrasi baru
dotnet ef database update                            # aplikasikan manual (app juga auto-migrate saat start)
```

Di env `Development`, `Storage:EmulatorHost` menunjuk ke `http://localhost:4443` (skip auth GCS).
Di Production kosongkan supaya pakai GCS asli + `Secret-Key/secret-key-gcs.json`.

### Deploy full-stack ke Docker

[docker-compose.yaml](docker-compose.yaml) sekarang membawa **5 service**: `db`, `rabbitmq`,
`gcs` (fake-gcs), `backend`, `frontend` (+ `gcs-init` one-shot yang bikin bucket `gcs-local-bucket`).

```bash
docker compose up -d --build      # build image backend + frontend lalu jalankan semua
# frontend  → http://localhost:3000   (UI + proxy /api)
# backend   → http://localhost:5111   (host port 5111 → container 8080, /health untuk healthcheck)
```

- **Dockerfile**: [backend/Dockerfile](backend/Dockerfile) (SDK 10 build → aspnet 10 runtime, HTTP :8080),
  [frontend/Dockerfile](frontend/Dockerfile) (bun build SvelteKit **adapter-node** → `build/index.js`).
- **Frontend adapter**: diganti dari `adapter-auto` ke `@sveltejs/adapter-node` di [frontend/vite.config.ts](frontend/vite.config.ts).
  `vite dev` tetap proxy `/api` + `/hubs` lewat Vite; build produksi proxy keduanya → `API_PROXY_TARGET`
  (default `http://backend:8080`) lewat [frontend/src/hooks.server.ts](frontend/src/hooks.server.ts).
  Hook itu **membungkus ulang** respons undici (`new Response(upstream.body, { headers: new Headers(...) })`) —
  header undici immutable → adapter-node crash `TypeError: immutable`; body tetap stream untuk SSE hub.
- **Progress realtime frontend**: [frontend/src/lib/api/progressHub.ts](frontend/src/lib/api/progressHub.ts)
  (klien `@microsoft/signalr`) → `/hubs/uploads`. Store [frontend/src/lib/stores/uploads.svelte.ts](frontend/src/lib/stores/uploads.svelte.ts)
  pakai hub sebagai jalur utama; polling REST cuma fallback saat hub putus > `HUB_FALLBACK_MS`.
- **Secret-Key**: tidak dibundel ke image — di-mount `./backend/Secret-Key:/app/Secret-Key:ro`.
  RSA PEM wajib ada di host sebelum `up`. Staging `.enc` pakai named volume `backend-staging`.
- **Env override backend** (di compose): `ConnectionStrings__DefaultConnection` → host `db`,
  `RabbitMq__Uri` → `rabbitmq`, `Storage__EmulatorHost` → `http://gcs:4443`,
  `Storage__Bucket` → `gcs-local-bucket`, `DisableHttpsRedirection=true` (kontainer HTTP-only).
- **`ORIGIN`** di service `frontend` **wajib** cocok dengan URL yang diakses browser
  (default `http://localhost:3000`). Kalau di balik domain/TLS lain, ganti — kalau tidak
  SvelteKit menolak upload multipart + request SignalR (`text/plain`) sebagai "cross-site"
  (CSRF jalan walau hook proxy short-circuit). `BODY_SIZE_LIMIT=Infinity`.
- **fake-gcs** dijalankan dengan `-public-host gcs:4443 -external-url http://gcs:4443` supaya
  session URI resumable yang dikembalikan ke kontainer backend bisa dijangkau (bukan `localhost`).
  Pakai GCS asli: kosongkan `Storage__EmulatorHost`, set `Storage__Bucket`, mount `secret-key-gcs.json`.

Round-trip (upload lewat `http://localhost:3000` lalu `GET /api/files/{id}/download`) sudah
diverifikasi byte-identik dengan seluruh stack jalan di Docker.

### Test

Belum ada project test. Smoke test manual: lihat contoh request di [backend/backend.http](backend/backend.http).
Saat project test dibuat: `dotnet test`, satu test `dotnet test --filter "FullyQualifiedName~NamaTest"`.

## Arsitektur target

Backend menerima file dari frontend, mengenkripsinya, mengupload ke Google Cloud Storage secara bertahap (resumable), lalu menyiarkan progress lewat RabbitMQ untuk ditampilkan frontend.

### Alur satu file

1. **Ingest** — endpoint upload menerima file (single atau batch dalam satu request `multipart/form-data`). Setiap file diberi `uploadId` dan baris `MetaData` awal (status: pending).
2. **Enkripsi AES-256-GCM** — enkripsi dilakukan **streaming per-chunk**, jangan muat seluruh file ke memori.
   - Kunci 256-bit dari konfigurasi/secret manager; **nonce 96-bit unik per file** (jangan pernah reuse nonce dengan kunci yang sama).
   - GCM auth tag (16 byte) per segmen disimpan agar bisa diverifikasi saat restore. Tentukan layout amplop (mis. header: versi + nonce + panjang chunk, lalu `[ciphertext][tag]` berulang).
   - `FileHash` di `MetaData` = hash plaintext asli (buat integritas end-to-end), dihitung saat streaming.
3. **Upload parsial ke GCS** — pakai **resumable upload** GCS (chunk kelipatan 256 KiB). Simpan `sessionUri` + offset byte terakhir yang sukses ke Postgres setelah tiap chunk.
   - Kalau gagal di tengah: lanjutkan dari offset terakhir memakai `sessionUri` yang tersimpan (query GCS `Range` untuk konfirmasi byte yang sudah diterima). **Jangan mulai ulang dari 0.**
   - Job resume harus idempoten dan aman dijalankan ulang.
4. **Event progress ke RabbitMQ** — setiap perubahan state (`queued` → `encrypting` → `uploading` dengan `%` → `completed` / `failed`) dipublish sebagai message ber-key `uploadId`. Frontend consume untuk progress bar.
   - Publish progress bersifat "fire and forget" untuk UX; **source of truth tetap Postgres**. Kalau publish gagal, jangan gagalkan upload.
5. **Finalisasi** — setelah GCS commit, update `MetaData` (`StorageUrl`, `FileSize`, `CreatedDate`, dsb.) dan publish event `completed`.

### Batch upload

Satu request bisa membawa banyak file. Proses tiap file independen — kegagalan satu file tidak membatalkan yang lain. Progress dilaporkan per `uploadId`; frontend menggabungkan untuk progress agregat.

### Layer

- `Controllers/` — endpoint HTTP tipis (terima request, validasi, delegasi ke service).
- `Services/` — orkestrasi: enkripsi, resumable upload, publish event, manajemen state resume.
- `Repositories/` — akses data `MetaData` + state upload (sessionUri, offset).
- `Data/` — `DbContext` EF Core + konfigurasi Postgres.

### Konfigurasi yang perlu ditambahkan ke appsettings / secrets

Connection string Postgres, kredensial service account GCS + nama bucket, koneksi RabbitMQ (host/vhost/exchange), kunci enkripsi AES-256 (via secret manager, **bukan** di appsettings yang di-commit). **Sudah ada** di [backend/appsettings.json](backend/appsettings.json): section `ConnectionStrings` / `Encryption` / `Storage` / `RabbitMq` / `Upload` (override per environment lewat `appsettings.{Environment}.json` atau env var, mis. di [docker-compose.yaml](docker-compose.yaml)). RSA PEM + service account JSON GCS ada di `backend/Secret-Key/` (tidak di-commit, di-mount ke kontainer).

## Catatan penting

- **`MetaData.FileSize` sudah `long`** (dulu `int` — overflow ~2 GB). `UploadJob.PlaintextSize`/`EncryptedSize`/`GcsCommittedOffset` juga `long`.
- Nonce AES-GCM diturunkan dari `chunkIndex` per file (nonce 12 B = 4 B nol ‖ `chunkIndex` 8 B BE) — unik per file karena DEK **acak per file**. Jangan pernah reuse DEK.
- Progress di RabbitMQ adalah cache tampilan, bukan state otoritatif. Rekonsiliasi progress dari Postgres saat frontend reconnect (`SubscribeBatch` balikin snapshot; polling REST fallback).
- `Storage:ResumableChunkSize` **wajib kelipatan 256 KiB** (di-validasi di constructor `GcsResumableUploader`, kalau tidak lempar saat start).
- Batas FE ([frontend/src/lib/config.ts](frontend/src/lib/config.ts)) harus tetap mirror `Upload:*` di appsettings (`MaxBatchFiles`, `MaxFileSizeBytes`).
- **Retensi file terenkripsi** (`Upload:RetainEncryptedFile`, default `false`; `Upload:RetainedPath`, default `staging/retained`). Saat Finalize: file `.src` (plaintext) **selalu** dihapus (`job.SrcPath` → `null`). File `.enc`: bila `RetainEncryptedFile=false` dihapus (`job.EncPath` → `null`); bila `true` dipindahkan (`File.Move`) ke `RetainedPath` dan `job.EncPath` di DB menunjuk lokasi retained itu setelah status `completed`. `RetainedPath` di Docker (`/app/staging/retained`) berada di bawah mount `/app/staging` → ikut named volume `backend-staging`, tidak perlu volume baru. Relokasi bersifat best-effort + idempoten: kegagalan tidak menggagalkan job (data aman di GCS, job sudah `Completed`). Retensi **tidak** berlaku untuk job `failed` — hanya jalur Finalize sukses. Validasi start-up: `RetainedPath` wajib diisi bila retensi aktif dan tidak boleh sama dengan `StagingPath`. Tidak ada janitor/TTL — pembersihan file retained di luar ruang lingkup saat ini.

## MCP

[.mcp.json](.mcp.json) mendaftarkan dua MCP server via Docker MCP gateway: profil `ai_coding` dan `database`.
