import { ACCEPTED, type FileKind } from '$lib/config';

/** Klamp + bulatkan persentase ke 0-100. */
export function pct(value: number): number {
	if (!Number.isFinite(value)) return 0;
	return Math.min(100, Math.max(0, Math.round(value)));
}

/** Ukuran byte ke string ringkas (1.4 MB). */
export function formatBytes(bytes: number): string {
	if (!Number.isFinite(bytes) || bytes <= 0) return '0 B';
	const units = ['B', 'KB', 'MB', 'GB', 'TB'];
	const i = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
	const value = bytes / 1024 ** i;
	return `${value.toFixed(value >= 10 || i === 0 ? 0 : 1)} ${units[i]}`;
}

function extensionOf(name: string): string {
	const dot = name.lastIndexOf('.');
	return dot >= 0 ? name.slice(dot).toLowerCase() : '';
}

/**
 * Tentukan kind dari nama file (prioritas) lalu MIME. Mengembalikan null bila tak dikenal.
 */
export function fileKind(name: string, mime?: string): FileKind | null {
	const ext = extensionOf(name);
	for (const spec of ACCEPTED) {
		if (spec.extensions.includes(ext)) return spec.kind;
	}
	if (mime) {
		for (const spec of ACCEPTED) {
			if (spec.mimes.includes(mime)) return spec.kind;
		}
	}
	return null;
}

/** Potong string di tengah supaya awal + ekstensi tetap terbaca. */
export function truncateMiddle(text: string, max = 32): string {
	if (text.length <= max) return text;
	const head = Math.ceil((max - 1) / 2);
	const tail = Math.floor((max - 1) / 2);
	return `${text.slice(0, head)}…${text.slice(text.length - tail)}`;
}
