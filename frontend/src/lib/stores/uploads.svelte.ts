import { browser } from '$app/environment';
import * as api from '$lib/api/uploads';
import { progressHub } from '$lib/api/progressHub';
import {
	HUB_FALLBACK_MS,
	LS_ACTIVE_BATCHES,
	POLL_MS,
	POLL_MS_HIDDEN,
	type FileKind
} from '$lib/config';
import type { UploadItem, UploadProgressNotification, UploadStatus } from '$lib/types';
import { isTerminal } from '$lib/types';
import { fileKind, pct } from '$lib/utils/format';

/**
 * Bentuk minimal yang bisa di-merge ke `items`: snapshot REST (`UploadStatusResponse`)
 * atau event hub (`UploadProgressNotification`). Keduanya membawa field di bawah ini.
 */
interface ProgressLike {
	uploadId: string;
	batchId: string;
	fileName: string;
	status: string;
	progress: number;
	error: string | null;
	attempt: number;
}

interface Poller {
	cancelled: boolean;
	timeout: ReturnType<typeof setTimeout> | null;
	errors: number;
	ticks: number;
}

/** Urutan maju status pipeline — dipakai menolak event hub yang datang terlambat. */
const STATUS_RANK: Record<UploadStatus, number> = {
	queued: 0,
	encrypting: 1,
	encrypted: 2,
	uploading: 3,
	completed: 4,
	failed: 4
};

function loadActiveBatches(): string[] {
	if (!browser) return [];
	try {
		const raw = localStorage.getItem(LS_ACTIVE_BATCHES);
		return raw ? (JSON.parse(raw) as string[]) : [];
	} catch {
		return [];
	}
}

function saveActiveBatches(ids: string[]) {
	if (!browser) return;
	try {
		if (ids.length) localStorage.setItem(LS_ACTIVE_BATCHES, JSON.stringify(ids));
		else localStorage.removeItem(LS_ACTIVE_BATCHES);
	} catch {
		/* storage tidak tersedia */
	}
}

class UploadManager {
	items = $state<UploadItem[]>([]);
	/** Error dari POST /api/uploads terakhir, ditampilkan di form. */
	submitError = $state<string | null>(null);
	/** Sedang mengirim body batch ke server. */
	submitting = $state(false);
	/** Hub terputus dan kita sedang mengandalkan polling REST. */
	reconnecting = $state(false);

	/** batchId yang masih dipantau (punya item non-terminal). */
	#tracked = new Set<string>();
	/** Poller REST fallback per batch — hanya hidup saat hub terputus. */
	#pollers = new Map<string, Poller>();
	#started = false;
	#hubConnected = false;
	#fallbackTimer: ReturnType<typeof setTimeout> | null = null;
	#unsub: Array<() => void> = [];

	get activeItems(): UploadItem[] {
		return this.items.filter((i) => !isTerminal(i.status));
	}

	get activeCount(): number {
		return this.activeItems.length;
	}

	get completedCount(): number {
		return this.items.filter((i) => i.status === 'completed').length;
	}

	get failedCount(): number {
		return this.items.filter((i) => i.status === 'failed').length;
	}

	get hasFailures(): boolean {
		return this.failedCount > 0;
	}

	get hasTerminal(): boolean {
		return this.items.some((i) => isTerminal(i.status));
	}

	get allDone(): boolean {
		return this.items.length > 0 && this.items.every((i) => isTerminal(i.status));
	}

	/** Progress agregat 0-100 di semua item yang tampil. */
	get overallPct(): number {
		if (this.items.length === 0) return 0;
		const sum = this.items.reduce(
			(acc, i) => acc + (i.status === 'completed' ? 100 : i.progress),
			0
		);
		return pct(sum / this.items.length);
	}

	/** Dipanggil sekali dari ProgressDock (client-only). Lanjutkan batch dari sesi sebelumnya. */
	start() {
		if (!browser || this.#started) return;
		this.#started = true;
		document.addEventListener('visibilitychange', this.#onVisibility);

		this.#unsub.push(
			progressHub.onProgress((n) => this.#onHubProgress(n)),
			progressHub.onStateChange((connected) => this.#onHubState(connected))
		);

		for (const batchId of loadActiveBatches()) this.#track(batchId);
	}

	stop() {
		if (!browser) return;
		document.removeEventListener('visibilitychange', this.#onVisibility);
		for (const fn of this.#unsub) fn();
		this.#unsub = [];
		this.#clearFallbackTimer();
		for (const batchId of [...this.#pollers.keys()]) this.#stopPoll(batchId);
		this.#tracked.clear();
		void progressHub.stop();
		this.#started = false;
	}

	#onVisibility = () => {
		// Saat tab kembali aktif, segarkan langsung dari sumber kebenaran.
		if (document.visibilityState === 'visible' && this.#tracked.size > 0) {
			void this.#resyncAll();
		}
	};

	async submit(files: { file: File; kind: FileKind }[], userId?: string): Promise<boolean> {
		if (!browser || files.length === 0) return false;
		this.submitError = null;
		this.submitting = true;

		const tmpIds = files.map(() => `tmp-${crypto.randomUUID()}`);
		const pending: UploadItem[] = files.map((f, idx) => ({
			uploadId: tmpIds[idx],
			batchId: '',
			fileName: f.file.name,
			kind: f.kind,
			phase: 'sending',
			status: 'queued',
			progress: 0,
			error: null,
			attempt: 0,
			acknowledged: false
		}));
		this.items = [...pending, ...this.items];

		try {
			const result = await api.createBatch(
				files.map((f) => f.file),
				{
					userId,
					onProgress: (fraction) => {
						const p = pct(fraction * 100);
						this.items = this.items.map((i) =>
							tmpIds.includes(i.uploadId) && i.phase === 'sending' ? { ...i, progress: p } : i
						);
					}
				}
			);

			// Ganti item sementara dengan uploadId asli (respons berurutan sesuai file dikirim).
			this.items = this.items.map((i) => {
				const idx = tmpIds.indexOf(i.uploadId);
				if (idx === -1) return i;
				const accepted = result.items[idx];
				if (!accepted) return i;
				return {
					...i,
					uploadId: accepted.uploadId,
					batchId: result.batchId,
					phase: 'server',
					status: 'queued',
					progress: 0
				};
			});

			this.#track(result.batchId);
			return true;
		} catch (err) {
			const message =
				err instanceof api.ApiError
					? err.message
					: err instanceof Error
						? err.message
						: 'Upload gagal';
			this.submitError = message;
			// Buang item sementara — batch tidak pernah dibuat di server.
			this.items = this.items.filter((i) => !tmpIds.includes(i.uploadId));
			return false;
		} finally {
			this.submitting = false;
		}
	}

	async retry(uploadId: string) {
		const item = this.items.find((i) => i.uploadId === uploadId);
		if (!item || item.status !== 'failed') return;
		this.items = this.items.map((i) =>
			i.uploadId === uploadId ? { ...i, status: 'queued', phase: 'server', error: null } : i
		);
		try {
			await api.retryUpload(uploadId);
			this.#track(item.batchId);
		} catch (err) {
			const message = err instanceof Error ? err.message : 'Retry gagal';
			this.items = this.items.map((i) =>
				i.uploadId === uploadId ? { ...i, status: 'failed', error: message } : i
			);
		}
	}

	retryAllFailed() {
		for (const item of this.items) {
			if (item.status === 'failed') void this.retry(item.uploadId);
		}
	}

	dismiss(uploadId: string) {
		this.items = this.items.filter((i) => i.uploadId !== uploadId || !isTerminal(i.status));
	}

	clearCompleted() {
		this.items = this.items.filter((i) => i.status !== 'completed');
	}

	dismissAll() {
		this.items = this.items.filter((i) => !isTerminal(i.status));
	}

	// ---- Pelacakan batch: hub jadi jalur utama, polling REST fallback ----------

	#track(batchId: string) {
		if (!batchId) return;
		this.#tracked.add(batchId);
		this.#registerBatch(batchId);
		void this.#syncBatch(batchId);
	}

	/** Ambil snapshot batch (lewat hub kalau bisa, kalau tidak REST) lalu merge. */
	async #syncBatch(batchId: string) {
		if (!this.#tracked.has(batchId)) return;
		try {
			const snap = await progressHub.subscribeBatch(batchId);
			this.#markConnected();
			if (snap) this.#merge(snap.items);
			this.#checkDone(batchId);
			return;
		} catch {
			/* hub tak tersedia — jatuh ke polling */
		}
		this.#hubConnected = false;
		this.#startPoll(batchId);
	}

	async #resyncAll() {
		for (const batchId of [...this.#tracked]) await this.#syncBatch(batchId);
	}

	#onHubProgress(n: UploadProgressNotification) {
		if (!this.#tracked.has(n.batchId)) return;
		this.#merge([n]);
		this.#checkDone(n.batchId);
	}

	#onHubState(connected: boolean) {
		if (connected) {
			this.#markConnected();
			void this.#resyncAll();
			return;
		}

		this.#hubConnected = false;
		// Beri tenggang: blip singkat yang di-recover auto-reconnect tak perlu polling.
		if (!this.#fallbackTimer && this.#tracked.size > 0) {
			this.#fallbackTimer = setTimeout(() => {
				this.#fallbackTimer = null;
				if (this.#hubConnected) return;
				for (const batchId of this.#tracked) this.#startPoll(batchId);
				this.#syncReconnecting();
			}, HUB_FALLBACK_MS);
		}
	}

	#markConnected() {
		this.#hubConnected = true;
		this.#clearFallbackTimer();
		for (const batchId of [...this.#pollers.keys()]) this.#stopPoll(batchId);
		this.#syncReconnecting();
	}

	#checkDone(batchId: string) {
		const batchItems = this.items.filter((i) => i.batchId === batchId);
		if (batchItems.length > 0 && batchItems.every((i) => isTerminal(i.status))) {
			this.#untrack(batchId);
		}
	}

	#untrack(batchId: string) {
		this.#tracked.delete(batchId);
		this.#unregisterBatch(batchId);
		this.#stopPoll(batchId);
		void progressHub.unsubscribeBatch(batchId);
		if (this.#tracked.size === 0) {
			this.#clearFallbackTimer();
			void progressHub.stop();
		}
		this.#syncReconnecting();
	}

	#registerBatch(batchId: string) {
		const ids = loadActiveBatches();
		if (!ids.includes(batchId)) saveActiveBatches([...ids, batchId]);
	}

	#unregisterBatch(batchId: string) {
		saveActiveBatches(loadActiveBatches().filter((id) => id !== batchId));
	}

	#clearFallbackTimer() {
		if (this.#fallbackTimer) {
			clearTimeout(this.#fallbackTimer);
			this.#fallbackTimer = null;
		}
	}

	#startPoll(batchId: string) {
		if (!this.#tracked.has(batchId) || this.#pollers.has(batchId)) return;
		this.#pollers.set(batchId, { cancelled: false, timeout: null, errors: 0, ticks: 0 });
		this.#syncReconnecting();
		void this.#tick(batchId);
	}

	#stopPoll(batchId: string) {
		const p = this.#pollers.get(batchId);
		if (!p) return;
		p.cancelled = true;
		if (p.timeout) clearTimeout(p.timeout);
		this.#pollers.delete(batchId);
	}

	async #tick(batchId: string) {
		const poller = this.#pollers.get(batchId);
		if (!poller || poller.cancelled) return;

		try {
			const batch = await api.getBatch(batchId);
			poller.errors = 0;
			if (batch) {
				this.#merge(batch.items);
				this.#checkDone(batchId);
				if (!this.#tracked.has(batchId)) return;
			}
		} catch {
			poller.errors += 1;
		}
		this.#syncReconnecting();

		if (poller.cancelled || !this.#tracked.has(batchId)) return;

		// Sesekali coba kembali ke hub (jangan spam negotiate tiap detik).
		if (poller.ticks++ % 5 === 0 && (await progressHub.ensureStarted())) {
			this.#markConnected();
			void this.#syncBatch(batchId);
			return;
		}

		const interval = document.visibilityState === 'hidden' ? POLL_MS_HIDDEN : POLL_MS;
		poller.timeout = setTimeout(() => void this.#tick(batchId), interval);
	}

	#syncReconnecting() {
		this.reconnecting = !this.#hubConnected && this.#pollers.size > 0;
	}

	#merge(incoming: ProgressLike[]) {
		const byId = new Map(incoming.map((r) => [r.uploadId, r]));
		let touched = false;

		const next = this.items.map((item) => {
			const r = byId.get(item.uploadId);
			if (!r) return item;
			const status = r.status as UploadStatus;

			// Tolak event basi / di luar urutan (hub bisa kirim ulang saat reconnect).
			if (item.phase === 'server') {
				const wentBackwards = STATUS_RANK[status] < STATUS_RANK[item.status];
				const sameStageButSlower =
					status === item.status && !isTerminal(status) && pct(r.progress) < item.progress;
				if (wentBackwards || sameStageButSlower) return item;
			}

			touched = true;
			return {
				...item,
				batchId: r.batchId || item.batchId,
				phase: 'server' as const,
				status,
				progress: status === 'completed' ? 100 : pct(r.progress),
				error: r.error,
				attempt: r.attempt
			};
		});

		// Item baru yang belum pernah kita lihat (mis. rekonsiliasi setelah reload).
		for (const r of incoming) {
			if (!this.items.some((i) => i.uploadId === r.uploadId)) {
				const status = r.status as UploadStatus;
				next.push({
					uploadId: r.uploadId,
					batchId: r.batchId,
					fileName: r.fileName,
					kind: (fileKind(r.fileName) ?? 'pdf') as FileKind,
					phase: 'server',
					status,
					progress: status === 'completed' ? 100 : pct(r.progress),
					error: r.error,
					attempt: r.attempt,
					acknowledged: false
				});
				touched = true;
			}
		}

		if (touched) this.items = next;
	}
}

export const uploads = new UploadManager();
