import { MAX_BYTES, MAX_FILES } from '$lib/config';
import type { ValidationResult } from '$lib/types';
import { fileKind, formatBytes } from './format';

/**
 * Validasi daftar file terhadap allowlist tipe + batas ukuran + batas jumlah batch.
 * Batas jumlah dihitung terhadap `existingCount` (file yang sudah dipilih sebelumnya).
 */
export function validateFiles(files: File[], existingCount = 0): ValidationResult {
	const accepted: File[] = [];
	const rejected: ValidationResult['rejected'] = [];
	let slots = Math.max(0, MAX_FILES - existingCount);

	for (const file of files) {
		if (fileKind(file.name, file.type) === null) {
			rejected.push({
				name: file.name,
				reason: 'Tipe tidak didukung (hanya PDF, DOCX, XLSX, JPEG)'
			});
			continue;
		}
		if (file.size <= 0) {
			rejected.push({ name: file.name, reason: 'File kosong' });
			continue;
		}
		if (file.size > MAX_BYTES) {
			rejected.push({
				name: file.name,
				reason: `Melebihi batas ${formatBytes(MAX_BYTES)} (${formatBytes(file.size)})`
			});
			continue;
		}
		if (slots <= 0) {
			rejected.push({ name: file.name, reason: `Melebihi ${MAX_FILES} file per batch` });
			continue;
		}
		slots -= 1;
		accepted.push(file);
	}

	return { accepted, rejected };
}

/** Buang duplikat berdasarkan nama + ukuran + lastModified. */
export function dedupeFiles(existing: File[], incoming: File[]): File[] {
	const key = (f: File) => `${f.name}::${f.size}::${f.lastModified}`;
	const seen = new Set(existing.map(key));
	const merged = [...existing];
	for (const f of incoming) {
		if (!seen.has(key(f))) {
			seen.add(key(f));
			merged.push(f);
		}
	}
	return merged;
}
