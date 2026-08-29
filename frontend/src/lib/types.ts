import type { FileKind } from './config';

/** Status pipeline dari backend (backend/Model/Enums/UploadStatus.cs), lowercase. */
export type UploadStatus =
	'queued' | 'encrypting' | 'encrypted' | 'uploading' | 'completed' | 'failed';

export const TERMINAL_STATUSES: readonly UploadStatus[] = ['completed', 'failed'];

export function isTerminal(status: UploadStatus): boolean {
	return TERMINAL_STATUSES.includes(status);
}

/** Fase di sisi klien: kirim body ke server, lalu pipeline server. */
export type UploadPhase = 'sending' | 'server';

/** Item pada respons POST /api/uploads. */
export interface UploadItemAccepted {
	uploadId: string;
	fileName: string;
	status: string;
}

/** Respons POST /api/uploads (202). */
export interface CreateBatchResult {
	batchId: string;
	items: UploadItemAccepted[];
}

/** Item pada respons GET /api/uploads/batch/{batchId}. */
export interface UploadStatusResponse {
	uploadId: string;
	batchId: string;
	status: UploadStatus;
	progress: number;
	fileName: string;
	bytesUploaded: number;
	totalBytes: number;
	metaDataId: string | null;
	storageUrl: string | null;
	error: string | null;
	attempt: number;
	updatedAt: string;
}

/** Respons GET /api/uploads/batch/{batchId}. */
export interface BatchStatusResponse {
	batchId: string;
	overallProgress: number;
	items: UploadStatusResponse[];
}

/**
 * Event `uploadProgress` dari Hub SignalR (backend/Contracts/UploadProgressNotification.cs).
 * Mirror UploadEvent RabbitMQ — cache tampilan, snapshot lewat SubscribeBatch/REST tetap
 * yang otoritatif.
 */
export interface UploadProgressNotification {
	uploadId: string;
	batchId: string;
	fileName: string;
	status: UploadStatus;
	progress: number;
	bytesUploaded: number;
	totalBytes: number;
	metaDataId: string | null;
	storageUrl: string | null;
	error: string | null;
	attempt: number;
	timestamp: string;
}

/** Model gabungan yang dirender dock. */
export interface UploadItem {
	uploadId: string;
	batchId: string;
	fileName: string;
	kind: FileKind;
	phase: UploadPhase;
	status: UploadStatus;
	/** 0-100. Saat phase 'sending' berasal dari progress XHR; selain itu dari backend. */
	progress: number;
	error: string | null;
	attempt: number;
	/** User sudah melihat hasil terminal (untuk auto-clear / dismiss). */
	acknowledged: boolean;
}

/** File yang ditolak validasi frontend. */
export interface RejectedFile {
	name: string;
	reason: string;
}

export interface ValidationResult {
	accepted: File[];
	rejected: RejectedFile[];
}
