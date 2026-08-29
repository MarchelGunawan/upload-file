import { describe, it, expect } from 'vitest';
import { statusView } from './status';
import type { UploadItem } from '$lib/types';

function item(over: Partial<UploadItem>): UploadItem {
	return {
		uploadId: 'x',
		batchId: 'b',
		fileName: 'a.pdf',
		kind: 'pdf',
		phase: 'server',
		status: 'queued',
		progress: 0,
		error: null,
		attempt: 0,
		acknowledged: false,
		...over
	};
}

describe('statusView', () => {
	it('fase sending selalu menang atas status backend', () => {
		expect(statusView(item({ phase: 'sending', status: 'queued' })).label).toBe(
			'Mengirim ke server'
		);
	});

	it('uploading determinate + tone accent', () => {
		const v = statusView(item({ status: 'uploading', progress: 40 }));
		expect(v.tone).toBe('accent');
		expect(v.indeterminate).toBe(false);
	});

	it('queued/encrypting indeterminate', () => {
		expect(statusView(item({ status: 'queued' })).indeterminate).toBe(true);
		expect(statusView(item({ status: 'encrypting' })).indeterminate).toBe(true);
	});

	it('completed success, failed danger', () => {
		expect(statusView(item({ status: 'completed' })).tone).toBe('success');
		expect(statusView(item({ status: 'failed' })).tone).toBe('danger');
	});
});
