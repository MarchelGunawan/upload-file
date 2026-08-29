import type { UploadItem, UploadStatus } from '$lib/types';

export type StatusTone = 'neutral' | 'accent' | 'success' | 'danger';

interface StatusView {
	label: string;
	tone: StatusTone;
	/** Bar tak tentu (tidak ada persentase bermakna). */
	indeterminate: boolean;
}

/** Label + tone untuk sebuah item, memperhitungkan fase 'sending' di sisi klien. */
export function statusView(item: UploadItem): StatusView {
	if (item.phase === 'sending') {
		return { label: 'Mengirim ke server', tone: 'neutral', indeterminate: false };
	}
	return byStatus(item.status);
}

function byStatus(status: UploadStatus): StatusView {
	switch (status) {
		case 'queued':
			return { label: 'Antre', tone: 'neutral', indeterminate: true };
		case 'encrypting':
			return { label: 'Mengenkripsi', tone: 'neutral', indeterminate: true };
		case 'encrypted':
			return { label: 'Menyiapkan unggahan', tone: 'neutral', indeterminate: true };
		case 'uploading':
			return { label: 'Mengunggah', tone: 'accent', indeterminate: false };
		case 'completed':
			return { label: 'Selesai', tone: 'success', indeterminate: false };
		case 'failed':
			return { label: 'Gagal', tone: 'danger', indeterminate: false };
	}
}
