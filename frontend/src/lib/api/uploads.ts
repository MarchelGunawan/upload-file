import type { BatchStatusResponse, CreateBatchResult } from '$lib/types';

const BASE = '/api';

export class ApiError extends Error {
	status: number;
	constructor(message: string, status: number) {
		super(message);
		this.name = 'ApiError';
		this.status = status;
	}
}

/** Ambil pesan dari body ProblemDetails / teks biasa. */
async function readError(res: Response): Promise<string> {
	try {
		const ct = res.headers.get('content-type') ?? '';
		if (ct.includes('json')) {
			const body = await res.json();
			return body.detail || body.title || body.message || res.statusText;
		}
		const text = await res.text();
		return text || res.statusText;
	} catch {
		return res.statusText;
	}
}

/**
 * POST /api/uploads — kirim batch multipart. Pakai XHR supaya dapat progress upload
 * body klien -> server (body dibuffer penuh server sebelum balas 202).
 */
export function createBatch(
	files: File[],
	opts: { userId?: string; onProgress?: (fraction: number) => void; signal?: AbortSignal } = {}
): Promise<CreateBatchResult> {
	return new Promise((resolve, reject) => {
		const form = new FormData();
		for (const file of files) form.append('files', file, file.name);
		if (opts.userId) form.append('userId', opts.userId);

		const xhr = new XMLHttpRequest();
		xhr.open('POST', `${BASE}/uploads`);
		xhr.responseType = 'json';

		xhr.upload.onprogress = (e) => {
			if (e.lengthComputable && opts.onProgress) opts.onProgress(e.loaded / e.total);
		};
		xhr.upload.onload = () => opts.onProgress?.(1);

		xhr.onload = () => {
			if (xhr.status === 202 || xhr.status === 200) {
				const body = xhr.response ?? (xhr.responseText ? JSON.parse(xhr.responseText) : null);
				resolve(body as CreateBatchResult);
			} else {
				const body = xhr.response ?? {};
				const msg = body.detail || body.title || xhr.responseText || `HTTP ${xhr.status}`;
				reject(new ApiError(msg, xhr.status));
			}
		};
		xhr.onerror = () => reject(new ApiError('Gagal terhubung ke server', 0));
		xhr.ontimeout = () => reject(new ApiError('Permintaan timeout', 0));

		if (opts.signal) {
			if (opts.signal.aborted) {
				xhr.abort();
				reject(new DOMException('Aborted', 'AbortError'));
				return;
			}
			opts.signal.addEventListener('abort', () => xhr.abort(), { once: true });
		}

		xhr.send(form);
	});
}

/** GET /api/uploads/batch/{batchId}. Mengembalikan null bila 404 (batch belum tersedia). */
export async function getBatch(
	batchId: string,
	signal?: AbortSignal
): Promise<BatchStatusResponse | null> {
	const res = await fetch(`${BASE}/uploads/batch/${batchId}`, { signal });
	if (res.status === 404) return null;
	if (!res.ok) throw new ApiError(await readError(res), res.status);
	return (await res.json()) as BatchStatusResponse;
}

/** POST /api/uploads/{uploadId}/retry. */
export async function retryUpload(uploadId: string): Promise<void> {
	const res = await fetch(`${BASE}/uploads/${uploadId}/retry`, { method: 'POST' });
	if (res.status === 202) return;
	// 409 = status sudah bukan 'failed'; perlakukan sebagai no-op, poll berikutnya menyegarkan.
	if (res.status === 409) return;
	throw new ApiError(await readError(res), res.status);
}

/** URL unduh (dekripsi round-trip) — GET /api/files/{uploadId}/download. */
export function downloadUrl(uploadId: string): string {
	return `${BASE}/files/${uploadId}/download`;
}
