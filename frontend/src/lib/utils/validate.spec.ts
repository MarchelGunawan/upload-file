import { describe, it, expect } from 'vitest';
import { validateFiles, dedupeFiles } from './validate';
import { MAX_BYTES } from '$lib/config';

function fakeFile(name: string, size: number, type = ''): File {
	return new File([new Uint8Array(Math.min(size, 8))], name, { type });
	// ukuran nyata di-override via defineProperty di bawah
}

function sized(name: string, size: number, type = ''): File {
	const f = fakeFile(name, size, type);
	Object.defineProperty(f, 'size', { value: size });
	return f;
}

describe('validateFiles', () => {
	it('menerima tipe yang diizinkan berdasarkan ekstensi', () => {
		const res = validateFiles([
			sized('a.pdf', 1000),
			sized('b.docx', 1000),
			sized('c.xlsx', 1000),
			sized('d.jpeg', 1000),
			sized('e.jpg', 1000)
		]);
		expect(res.accepted).toHaveLength(5);
		expect(res.rejected).toHaveLength(0);
	});

	it('menolak tipe yang tidak diizinkan', () => {
		const res = validateFiles([sized('malware.exe', 10), sized('note.txt', 10)]);
		expect(res.accepted).toHaveLength(0);
		expect(res.rejected).toHaveLength(2);
	});

	it('menolak file kosong dan file kelewat besar', () => {
		const res = validateFiles([sized('empty.pdf', 0), sized('huge.pdf', MAX_BYTES + 1)]);
		expect(res.accepted).toHaveLength(0);
		expect(res.rejected.map((r) => r.reason.slice(0, 5))).toEqual(['File ', 'Meleb']);
	});

	it('menghormati sisa slot batch', () => {
		const res = validateFiles([sized('a.pdf', 10), sized('b.pdf', 10)], 49);
		expect(res.accepted).toHaveLength(1);
		expect(res.rejected).toHaveLength(1);
	});
});

describe('dedupeFiles', () => {
	it('membuang file identik', () => {
		const a = sized('a.pdf', 100);
		const dup = sized('a.pdf', 100);
		Object.defineProperty(dup, 'lastModified', { value: (a as File).lastModified });
		const merged = dedupeFiles([a], [dup, sized('b.pdf', 100)]);
		expect(merged).toHaveLength(2);
	});
});
