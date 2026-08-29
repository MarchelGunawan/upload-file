// Konfigurasi upload — mirror batas backend (backend/appsettings.json section "Upload").

/** Batas jumlah file per batch (backend: Upload:MaxBatchFiles). */
export const MAX_FILES = 50;

/** Batas ukuran per file dalam byte = 5 GiB (backend: Upload:MaxFileSizeBytes). */
export const MAX_BYTES = 5_368_709_120;

/**
 * Path hub SignalR progress (di-proxy ke backend lewat vite.config.ts / hooks.server.ts).
 * Jalur utama progress; polling REST di bawah cuma fallback saat hub terputus.
 */
export const HUB_PATH = '/hubs/uploads';

/**
 * Tenggang setelah hub terputus sebelum polling REST fallback dinyalakan (ms).
 * Blip singkat (auto-reconnect SignalR) tak perlu memicu polling.
 */
export const HUB_FALLBACK_MS = 5000;

/** Interval polling status batch (fallback) saat tab aktif (ms). Backend throttle event 750 ms. */
export const POLL_MS = 1000;

/** Interval polling (fallback) saat tab tersembunyi (ms). */
export const POLL_MS_HIDDEN = 5000;

export type FileKind = 'pdf' | 'docx' | 'xlsx' | 'jpeg';

type AcceptSpec = {
	kind: FileKind;
	label: string;
	extensions: string[];
	mimes: string[];
};

/**
 * Allowlist tipe file. Ekstensi diprioritaskan saat validasi karena browser sering
 * mengirim content-type kosong untuk docx/xlsx.
 */
export const ACCEPTED: AcceptSpec[] = [
	{
		kind: 'pdf',
		label: 'PDF',
		extensions: ['.pdf'],
		mimes: ['application/pdf']
	},
	{
		kind: 'docx',
		label: 'DOCX',
		extensions: ['.docx'],
		mimes: ['application/vnd.openxmlformats-officedocument.wordprocessingml.document']
	},
	{
		kind: 'xlsx',
		label: 'XLSX',
		extensions: ['.xlsx'],
		mimes: ['application/vnd.openxmlformats-officedocument.spreadsheetml.sheet']
	},
	{
		kind: 'jpeg',
		label: 'JPEG',
		extensions: ['.jpg', '.jpeg'],
		mimes: ['image/jpeg']
	}
];

/** Nilai untuk atribut `accept` pada <input type="file">. */
export const ACCEPT_ATTR = ACCEPTED.flatMap((s) => [...s.extensions, ...s.mimes]).join(',');

/** z-index dock — satu-satunya layer di atas konten halaman. */
export const Z_DOCK = 60;

/** Kunci localStorage untuk daftar batch aktif (rekonsiliasi saat reload). */
export const LS_ACTIVE_BATCHES = 'gcs:activeBatches';

/** Kunci sessionStorage untuk state collapse dock. */
export const SS_DOCK_COLLAPSED = 'gcs:dockCollapsed';
