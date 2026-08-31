# GCS — Encrypted Resumable Upload ke Google Cloud Storage

Layanan upload file yang **mengenkripsi setiap file (AES-256-GCM) sebelum meninggalkan
server**, mengunggahnya ke Google Cloud Storage secara **resumable** (tahan putus di
tengah, lanjut dari byte terakhir — bukan dari 0), dan menyiarkan **progress realtime** ke
browser lewat RabbitMQ → SignalR. Postgres adalah _source of truth_ untuk status.

Round-trip sudah diverifikasi: upload lewat UI → `GET /api/files/{id}/download` menghasilkan
byte identik dengan file asli.

> Dokumen ini berbahasa Indonesia atas permintaan pemilik repo. Panduan internal untuk
> agen/kontributor ada di [CLAUDE.md](CLAUDE.md).

---

## Arsitektur

```
Browser (SvelteKit)
  │  POST /api/uploads  multipart/form-data
  ▼
SvelteKit server  ── proxy same-origin /api + /hubs → backend
  │
  ▼
Backend .NET 10
  UploadController → UploadIngestService ──insert UploadJob(Queued)──▶ Postgres
                          │  file → staging {uploadId}.src
                          └─ UploadJobQueue (Channel in-process)
                                     │
                                     ▼
  UploadBackgroundWorker (paralelisme terbatas) → UploadProcessingService
       1. Encrypt   AES-256-GCM streaming → staging {uploadId}.enc
                    DEK acak/file, di-wrap RSA-OAEP; SHA-256 plaintext
                    → persist MetaData
       2. Upload    GCS resumable, chunk 256 KiB·kelipatan
                    persist sessionUri + committed offset + progress / chunk
       3. Finalize   status Completed
                    .src (plaintext) selalu dihapus;
                    .enc dihapus ATAU dipindah ke RetainedPath (tergantung config)
                          │
                          └─ tiap transisi → RabbitMQ exchange "uploads" (fire-and-forget)
                                     │
                                     ▼
  UploadEventConsumer (koneksi RabbitMQ terpisah) → SignalR Hub /hubs/uploads
                                     │
                                     ▼
Browser: klien SignalR → progress bar per file + agregat
         (fallback: polling GET /api/uploads/batch/{batchId})
```

Detail alur langkah demi langkah ada di [CLAUDE.md → "Alur FE → BE"](CLAUDE.md).

### Keputusan desain

| Hal | Pilihan | Alasan |
|---|---|---|
| Enkripsi | Ditulis ke file staging `.enc` dulu, bukan stream langsung ke GCS | Resume idempoten — bisa lanjut upload tanpa enkripsi ulang |
| Job dispatch | In-process `Channel` + `BackgroundService` | Sederhana; RabbitMQ khusus event progress, bukan antrian kerja |
| Progress | RabbitMQ → SignalR (SSE + LongPolling, **tanpa WebSocket**) | Proxy frontend hanya meneruskan HTTP biasa, tidak upgrade WS |
| Source of truth | Postgres (`UploadJob`) | Event RabbitMQ/SignalR = cache tampilan, boleh hilang |
| Fan-out multi-instance | Tiap instance backend punya queue RabbitMQ exclusive sendiri | Tak perlu SignalR backplane (tapi SSE/LongPolling butuh sticky session — belum ditangani) |
| Retensi `.enc` | Default hapus semua staging setelah `completed`; opsional pertahankan `.enc` di folder terpisah (`Upload:RetainEncryptedFile`) | Debug / re-upload manual tanpa enkripsi ulang. `.src` plaintext tetap selalu dihapus |

---

## Teknologi

- **Backend**: .NET 10 (`net10.0`), ASP.NET Core Controllers + SignalR, EF Core (Npgsql), Polly.
- **Frontend**: SvelteKit 2 + Svelte 5 (runes) + Tailwind CSS 4, `@sveltejs/adapter-node`, `@microsoft/signalr`.
- **Infra**: PostgreSQL, RabbitMQ (topic exchange), Google Cloud Storage (atau `fake-gcs-server` untuk lokal).
- **Kripto**: AES-256-GCM (enkripsi file, streaming per-chunk), RSA-OAEP-SHA256 (wrap DEK per file).

---

## Struktur repo

```
backend/
  Controllers/         UploadController, FilesController
  Services/
    Upload/             Ingest, Queue, BackgroundWorker, ProcessingService (orkestrasi),
                        ReconciliationWorker, StatusQuery
    Crypto/             AesGcmFileEncryptionService, RsaKeyWrapService, EncryptionEnvelope
    Storage/            GcsResumableUploader (protokol resumable level-HTTP)
    Messaging/          RabbitMqUploadEventPublisher, UploadEventConsumer (bridge → SignalR)
  Hubs/                 UploadProgressHub (/hubs/uploads) + SignalRUploadProgressNotifier
  Data/                 AppDbContext, Configurations/, Migrations/
  Model/                UploadJob (state otoritatif), MetaData, Enums/UploadStatus
  Configuration/        EncryptionOptions, StorageOptions, RabbitMqOptions, UploadOptions
  Secret-Key/           RSA PEM + service account GCS JSON (TIDAK di-commit)
frontend/
  src/routes/           +page.svelte (halaman upload)
  src/lib/components/    UploadForm, UploadDropzone, ProgressDock/Item/Bar
  src/lib/api/           uploads.ts (REST), progressHub.ts (SignalR)
  src/lib/stores/        uploads.svelte.ts (UploadManager — merge, fallback, rekonsiliasi)
  src/lib/config.ts      batas & allowlist (mirror backend)
  src/hooks.server.ts    proxy /api + /hubs → backend (produksi)
docker-compose.yaml     db + rabbitmq + gcs(+init) + backend + frontend
```

---

## Menjalankan

### Opsi A — full-stack via Docker (paling cepat)

Prasyarat: Docker, dan RSA PEM di `backend/Secret-Key/` (`public_key_8_2026.pem`,
`private_key_8_2026.pem`).

```bash
docker compose up -d --build
# frontend → http://localhost:3000   (UI + proxy /api)
# backend  → http://localhost:5111   (host 5111 → container 8080; /health untuk cek)
# rabbitmq → http://localhost:15672  (guest / guest)
```

Service `gcs-init` (one-shot) otomatis membuat bucket emulator. Staging `.enc` dipersist di
named volume `backend-staging` supaya resume selamat dari restart.

> `ORIGIN` service `frontend` di compose **wajib** cocok dengan URL yang dibuka browser
> (default `http://localhost:3000`). Kalau di balik domain/TLS lain, ganti — kalau tidak
> SvelteKit menolak upload multipart & request SignalR sebagai "cross-site".

Pakai **GCS asli** alih-alih emulator: kosongkan `Storage__EmulatorHost`, set
`Storage__Bucket`, mount `secret-key-gcs.json`.

### Opsi B — backend lokal + infra Docker

```bash
# 1. Infra pendukung saja
docker compose up -d db rabbitmq gcs
curl -X POST "http://localhost:4443/storage/v1/b?project=test" \
  -H "Content-Type: application/json" -d '{"name":"gcs-local-bucket"}'

# 2. Backend (dari folder backend/)
cd backend
dotnet restore
dotnet run                 # http://localhost:5111 (env Development)
# atau: dotnet watch run   # hot reload

# 3. Frontend (dari folder frontend/)
cd frontend
npm install
npm run dev                # http://localhost:5173, proxy /api + /hubs → :5111
```

Di env `Development`, `Storage:EmulatorHost` menunjuk ke `http://localhost:4443` (auth GCS
di-skip). Migrasi EF Core dijalankan otomatis saat backend start (`db.Database.Migrate()`).

### Migrasi EF Core (manual)

```bash
dotnet tool install --global dotnet-ef
cd backend
dotnet ef migrations add <Nama> -o Data/Migrations
dotnet ef database update
```

### Build produksi

```bash
cd backend  && dotnet build -c Release
cd frontend && npm run build          # adapter-node → build/index.js
```

---

## Konfigurasi

Backend membaca dari `appsettings.json` (+ `appsettings.{Environment}.json` + env var).
Semua section di-`Bind` dengan `ValidateOnStart`.

| Section | Key | Default | Catatan |
|---|---|---|---|
| `ConnectionStrings` | `DefaultConnection` | `Host=localhost;…;Database=GCS` | Postgres |
| `Encryption` | `PublicKeyPath` / `PrivateKeyPath` | `Secret-Key/…_8_2026.pem` | RSA wrap/unwrap DEK |
| | `KeyId` | `private_key_8_2026` | untuk rotasi kunci nanti |
| | `PlaintextChunkSize` | `4194304` (4 MiB) | ukuran segmen AES-GCM |
| `Storage` | `Bucket` | — | nama bucket GCS |
| | `EmulatorHost` | `""` | isi = pakai emulator, kosong = GCS asli |
| | `CredentialsPath` | `Secret-Key/secret-key-gcs.json` | service account, diabaikan bila emulator |
| | `ObjectPrefix` | `uploads` | prefix nama objek |
| | `ResumableChunkSize` | `8388608` (8 MiB) | **wajib kelipatan 256 KiB** |
| `RabbitMq` | `Uri` | `amqp://guest:guest@localhost:5672` | |
| | `Exchange` / `ExchangeType` | `uploads` / `topic` | |
| | `ProgressBindingKey` | `upload.*` | binding queue bridge |
| `Upload` | `StagingPath` | `staging` | folder `.src` + `.enc` |
| | `MaxParallelFiles` | `3` | paralelisme background worker |
| | `MaxFileSizeBytes` | `5368709120` (5 GiB) | |
| | `MaxBatchFiles` | `50` | |
| | `ProgressEventMinIntervalMs` | `750` | throttle event `uploading` |
| | `MaxAttempts` | `3` | retry otomatis sebelum `Failed` |
| | `RetainEncryptedFile` | `false` | `true` = `.enc` tidak dihapus setelah upload sukses, dipindah ke `RetainedPath`. `.src` tetap dihapus |
| | `RetainedPath` | `staging/retained` | tujuan `.enc` yang dipertahankan. **Wajib diisi & berbeda dari `StagingPath`** bila retensi aktif — kalau tidak, app gagal start ([DependencyInjection.cs:21-26](backend/Infrastructure/DependencyInjection.cs)) |

Env var override (compose): pakai `__` sebagai pemisah, mis.
`ConnectionStrings__DefaultConnection`, `Storage__EmulatorHost`, `RabbitMq__Uri`,
`DisableHttpsRedirection=true` (kontainer HTTP-only). Compose sudah menyetel
`Upload__RetainEncryptedFile: "false"` + `Upload__RetainedPath: "/app/staging/retained"` —
`RetainedPath` ada di bawah mount `/app/staging` sehingga ikut named volume `backend-staging`
(tak perlu volume baru bila retensi diaktifkan).

Batas frontend ada di [frontend/src/lib/config.ts](frontend/src/lib/config.ts) dan harus
mirror `Upload:*` (`MAX_FILES`, `MAX_BYTES`). Allowlist tipe file: PDF, DOCX, XLSX, JPEG.

---

## API

| Method | Endpoint | Deskripsi |
|---|---|---|
| `POST` | `/api/uploads` | Upload batch (`multipart/form-data`, field `files[]`, opsional `userId`). → **202** `{ batchId, items:[{ uploadId, fileName, status }] }` |
| `GET` | `/api/uploads/{uploadId}` | Status satu file (`UploadStatusResponse`) |
| `GET` | `/api/uploads/batch/{batchId}` | Status agregat batch (`BatchStatusResponse`, `overallProgress` + `items[]`). Dipakai FE sebagai fallback + rekonsiliasi |
| `POST` | `/api/uploads/{uploadId}/retry` | Re-enqueue job `failed`. **202** kalau ok, **409** kalau status bukan `failed` |
| `GET` | `/api/files/{uploadId}/download` | Restore: unduh dari GCS → unwrap DEK (private key) → dekripsi + verifikasi SHA-256 → stream file asli. **409** bila belum `Completed` |
| `GET` | `/health` | Healthcheck |
| WS-less Hub | `/hubs/uploads` | SignalR (SSE + LongPolling). Klien: `SubscribeBatch(batchId)` → snapshot + join grup; `UnsubscribeBatch`. Server → klien: event `uploadProgress` (`UploadProgressNotification`) |

Status pipeline (lowercase di payload): `queued` → `encrypting` → `encrypted` →
`uploading` → `completed` | `failed`.

Contoh request siap pakai: [backend/backend.http](backend/backend.http).
OpenAPI (Development): `GET /openapi/v1.json`.

---

## Keamanan & integritas

- **AES-256-GCM streaming per-chunk** — file tidak pernah dimuat penuh ke memori. DEK
  **acak per file**; nonce 96-bit diturunkan dari `chunkIndex` (unik karena DEK unik).
  Auth tag GCM 16 B per segmen + AAD (`magic ‖ version ‖ chunkIndex`).
- **DEK di-wrap RSA-OAEP-SHA256** dengan public key, disimpan base64 di `MetaData.WrapKey`
  dan di dalam header amplop. Unwrap hanya di jalur download (butuh private key).
- **`FileHash`** di `MetaData` = SHA-256 plaintext asli, dihitung saat enkripsi dan
  diverifikasi saat dekripsi → integritas end-to-end.
- Layout amplop `.enc`: header 311 B (`GCSENC1`, chunkSize, plaintextLen, SHA-256, wrapped
  DEK) → `[ctLen][ciphertext][tag]` berulang → trailer `GEND` + chunkCount. Detail:
  [backend/Services/Crypto/EncryptionEnvelope.cs](backend/Services/Crypto/EncryptionEnvelope.cs).
- **Kunci & kredensial tidak di-commit** — `backend/Secret-Key/` di-mount ke kontainer,
  wajib disiapkan di host sebelum `docker compose up`.
- **Staging plaintext selalu dihapus** — file `.src` dihapus di tahap Finalize begitu job
  `completed` ([UploadProcessingService.cs:254-256](backend/Services/Upload/UploadProcessingService.cs)).
  Bila `Upload:RetainEncryptedFile=true`, file `.enc` tetap tersimpan di disk server
  (`RetainedPath`): isinya masih terenkripsi AES-256-GCM dengan DEK yang di-wrap RSA, jadi
  tak berguna tanpa private key — tapi konsumsi disk jadi tanggungan operator (lihat Ketahanan).

---

## Ketahanan

- **Resume idempoten** — `GcsSessionUri` + `GcsCommittedOffset` dipersist per chunk. Saat
  restart / retry, `UploadProcessingService` cek `.enc` yang sudah ada dan lanjut upload
  dari offset terakhir (query `Range` GCS), bukan dari 0.
- **UploadReconciliationWorker** — saat startup, semua job non-terminal di-enqueue ulang.
- **Retry otomatis** — Polly (error HTTP/IO transient) di level chunk; kegagalan job
  di-retry sampai `Upload:MaxAttempts` lalu ditandai `Failed`.
- **Batch independen** — kegagalan satu file tidak membatalkan file lain di batch yang sama.
- **FE fallback** — kalau hub SignalR putus > `HUB_FALLBACK_MS`, store beralih ke polling
  `GET /api/uploads/batch/{id}`; batch aktif disimpan di `localStorage` untuk rekonsiliasi
  setelah reload.
- **Retensi `.enc` (opsional)** — bila `Upload:RetainEncryptedFile=true`, tahap Finalize
  memindahkan `.enc` dari `StagingPath` ke `RetainedPath` alih-alih menghapusnya
  ([UploadProcessingService.cs:269-312](backend/Services/Upload/UploadProcessingService.cs)).
  Relokasi ini **best-effort + idempoten**: dibungkus try/catch (gagal pindah tak
  menggagalkan job karena data sudah aman di GCS), dan aman dipanggil ulang saat
  crash-restart lewat cek `File.Exists` + `File.Move`. Setelah `completed`,
  `UploadJob.EncPath` menunjuk ke lokasi retained (atau `null` bila dihapus) — tanpa migrasi DB.
  Hanya job yang mencapai `completed` yang diretensi; job `failed` yang menyisakan `.enc` di
  staging = perilaku lama (tidak berubah).
- **Tidak ada janitor / TTL otomatis** — file retained tidak pernah dibersihkan sendiri.
  Mengaktifkan retensi = wajib pantau disk (hingga 5 GiB/file × 50 file/batch) dan bersihkan
  `RetainedPath` secara manual.

---

## Testing

Belum ada project test backend. Smoke test manual: [backend/backend.http](backend/backend.http).

Frontend punya unit test (Vitest):

```bash
cd frontend
npm test            # sekali jalan
npm run test:unit   # watch
npm run check       # svelte-check + tsc
npm run lint        # prettier + eslint
```
