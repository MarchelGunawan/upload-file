# Frontend GCS — Upload UI

SvelteKit 2 + Svelte 5 (runes) + Tailwind v4. UI untuk mengunggah file (PDF, DOCX, XLSX, JPEG)
ke pipeline backend `/api/uploads`, dengan panel progres di sudut kanan bawah.

## Peta kode

- [src/routes/+page.svelte](src/routes/+page.svelte) — halaman form upload.
- [src/routes/+layout.svelte](src/routes/+layout.svelte) — mount `<ProgressDock />` global + import font.
- [src/lib/config.ts](src/lib/config.ts) — allowlist tipe file, batas (mirror `backend/appsettings.json` section `Upload`), interval polling.
- [src/lib/api/uploads.ts](src/lib/api/uploads.ts) — `createBatch` (XHR + progress), `getBatch`, `retryUpload`, `downloadUrl`.
- [src/lib/stores/uploads.svelte.ts](src/lib/stores/uploads.svelte.ts) — `UploadManager`: state item, poller per batch (sadar Page Visibility), retry, persist batch aktif ke `localStorage`.
- [src/lib/components/](src/lib/components/) — `UploadForm`, `UploadDropzone`, `ProgressDock`, `ProgressItem`, `ProgressBar`, `FileTypeIcon`.
- [src/lib/utils/](src/lib/utils/) — `validate.ts` (tipe/ukuran/jumlah), `status.ts` (status → label/tone), `format.ts`.

## Transport progres

Tidak ada push realtime dari backend (RabbitMQ tidak dijembatani ke browser). Progres diambil dengan
polling `GET /api/uploads/batch/{batchId}` tiap 1 dtk (5 dtk saat tab tersembunyi), berhenti saat
semua item batch terminal. Sumber kebenaran = Postgres via REST.

## Backend

Dev memakai proxy Vite `/api` → `http://localhost:5111` (lihat [vite.config.ts](vite.config.ts)),
jadi tidak perlu CORS. Jalankan backend dari `../backend` (`dotnet run`).

Catatan: allowlist tipe file saat ini hanya di frontend — backend (`UploadIngestService`) belum
memvalidasi MIME/ekstensi.

## Developing

Once you've created a project and installed dependencies with `npm install` (or `pnpm install` or `yarn`), start a development server:

```sh
npm run dev

# or start the server and open the app in a new browser tab
npm run dev -- --open
```

## Building

To create a production version of your app:

```sh
npm run build
```

You can preview the production build with `npm run preview`.

> To deploy your app, you may need to install an [adapter](https://svelte.dev/docs/kit/adapters) for your target environment.
