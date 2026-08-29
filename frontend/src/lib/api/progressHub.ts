import { browser } from '$app/environment';
import {
	HttpTransportType,
	HubConnectionBuilder,
	HubConnectionState,
	type HubConnection
} from '@microsoft/signalr';
import { HUB_PATH } from '$lib/config';
import type { BatchStatusResponse, UploadProgressNotification } from '$lib/types';

type ProgressListener = (n: UploadProgressNotification) => void;
type StateListener = (connected: boolean) => void;

/**
 * Klien SignalR untuk progress upload. Backend membatasi transport ke SSE + long polling
 * (WebSocket dimatikan karena proxy frontend cuma meneruskan HTTP biasa).
 *
 * Satu koneksi dipakai bersama semua batch; `subscribeBatch` cukup dipanggil per batch.
 * Auto-reconnect ditangani SignalR; kalau koneksi benar-benar mati, store yang jatuh ke
 * polling REST.
 */
class ProgressHub {
	#conn: HubConnection | null = null;
	#starting: Promise<void> | null = null;
	#progress = new Set<ProgressListener>();
	#state = new Set<StateListener>();

	get connected(): boolean {
		return this.#conn?.state === HubConnectionState.Connected;
	}

	/** Daftar listener event `uploadProgress`. Mengembalikan fungsi unsubscribe. */
	onProgress(fn: ProgressListener): () => void {
		this.#progress.add(fn);
		return () => this.#progress.delete(fn);
	}

	/** Daftar listener perubahan status koneksi (true = tersambung). */
	onStateChange(fn: StateListener): () => void {
		this.#state.add(fn);
		return () => this.#state.delete(fn);
	}

	/** Pastikan koneksi hidup. Return false kalau gagal (pemanggil lanjut ke polling). */
	async ensureStarted(): Promise<boolean> {
		if (!browser) return false;
		const conn = (this.#conn ??= this.#build());

		if (this.connected) return true;

		if (this.#starting) {
			try {
				await this.#starting;
			} catch {
				/* diperiksa di bawah */
			}
			return this.connected;
		}

		// Connecting / Reconnecting tanpa start() dari kita — biarkan SignalR yang urus.
		if (conn.state !== HubConnectionState.Disconnected) return false;

		this.#starting = conn.start().finally(() => {
			this.#starting = null;
		});

		try {
			await this.#starting;
			this.#emitState(true);
			return true;
		} catch {
			this.#emitState(false);
			return false;
		}
	}

	/**
	 * Ikut mendengarkan progress satu batch dan ambil snapshot awal dari Postgres.
	 * Melempar kalau hub tak bisa tersambung.
	 */
	async subscribeBatch(batchId: string): Promise<BatchStatusResponse | null> {
		if (!(await this.ensureStarted())) throw new Error('Hub progres tidak tersambung');
		const snap = await this.#conn!.invoke<BatchStatusResponse | null>('SubscribeBatch', batchId);
		return snap ?? null;
	}

	async unsubscribeBatch(batchId: string): Promise<void> {
		if (!this.connected) return;
		try {
			await this.#conn!.invoke('UnsubscribeBatch', batchId);
		} catch {
			/* best-effort */
		}
	}

	async stop(): Promise<void> {
		const conn = this.#conn;
		if (conn && conn.state !== HubConnectionState.Disconnected) {
			try {
				await conn.stop();
			} catch {
				/* ignore */
			}
		}
	}

	#build(): HubConnection {
		const conn = new HubConnectionBuilder()
			.withUrl(HUB_PATH, {
				transport: HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling
			})
			.withAutomaticReconnect({
				// Coba selamanya, backoff dinaikkan sampai maksimum 15 dtk.
				nextRetryDelayInMilliseconds: (ctx) =>
					ctx.previousRetryCount === 0
						? 0
						: Math.min(15_000, 1_000 * 2 ** Math.min(ctx.previousRetryCount, 4))
			})
			.build();

		conn.on('uploadProgress', (n: UploadProgressNotification) => {
			for (const fn of this.#progress) fn(n);
		});
		conn.onreconnecting(() => this.#emitState(false));
		conn.onreconnected(() => this.#emitState(true));
		conn.onclose(() => this.#emitState(false));

		return conn;
	}

	#emitState(connected: boolean) {
		for (const fn of this.#state) fn(connected);
	}
}

export const progressHub = new ProgressHub();
