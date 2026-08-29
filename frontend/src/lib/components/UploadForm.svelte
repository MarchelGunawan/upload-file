<script lang="ts">
	import { fade } from 'svelte/transition';
	import type { FileKind } from '$lib/config';
	import type { RejectedFile } from '$lib/types';
	import { uploads } from '$lib/stores/uploads.svelte';
	import { fileKind, formatBytes } from '$lib/utils/format';
	import { dedupeFiles, validateFiles } from '$lib/utils/validate';
	import UploadDropzone from './UploadDropzone.svelte';
	import FileTypeIcon from './FileTypeIcon.svelte';
	import X from 'phosphor-svelte/lib/X';
	import Warning from 'phosphor-svelte/lib/Warning';

	type Picked = { file: File; kind: FileKind };

	let selected = $state<Picked[]>([]);
	let rejected = $state<RejectedFile[]>([]);

	const totalBytes = $derived(selected.reduce((sum, p) => sum + p.file.size, 0));

	function addFiles(incoming: File[]) {
		const existingFiles = selected.map((p) => p.file);
		const merged = dedupeFiles(existingFiles, incoming);
		const fresh = merged.slice(existingFiles.length);
		const { accepted, rejected: bad } = validateFiles(fresh, selected.length);
		selected = [
			...selected,
			...accepted.map((file) => ({ file, kind: fileKind(file.name, file.type) as FileKind }))
		];
		rejected = bad;
		uploads.submitError = null;
	}

	function remove(index: number) {
		selected = selected.filter((_, i) => i !== index);
	}

	function clearRejected() {
		rejected = [];
	}

	async function submit() {
		if (selected.length === 0 || uploads.submitting) return;
		const ok = await uploads.submit(selected);
		if (ok) {
			selected = [];
			rejected = [];
		}
	}
</script>

<div class="flex flex-col gap-4">
	<UploadDropzone disabled={uploads.submitting} onfiles={addFiles} />

	{#if rejected.length > 0}
		<div
			class="flex flex-col gap-1.5 rounded-lg border border-danger/40 bg-danger-soft px-3.5 py-2.5"
			transition:fade={{ duration: 120 }}
		>
			<div class="flex items-center justify-between">
				<span class="flex items-center gap-1.5 text-xs font-medium text-danger">
					<Warning size={13} weight="fill" />
					{rejected.length} file tidak bisa ditambahkan
				</span>
				<button
					type="button"
					class="text-xs text-danger/80 hover:text-danger"
					onclick={clearRejected}>Tutup</button
				>
			</div>
			<ul class="flex flex-col gap-0.5">
				{#each rejected as r (r.name + r.reason)}
					<li class="text-[11px] text-danger/90">
						<span class="font-medium">{r.name}</span> · {r.reason}
					</li>
				{/each}
			</ul>
		</div>
	{/if}

	{#if uploads.submitError}
		<div
			class="flex items-center gap-2 rounded-lg border border-danger/40 bg-danger-soft px-3.5 py-2.5 text-xs text-danger"
			transition:fade={{ duration: 120 }}
		>
			<Warning size={14} weight="fill" />
			{uploads.submitError}
		</div>
	{/if}

	{#if selected.length > 0}
		<ul class="divide-y divide-border overflow-hidden rounded-lg border border-border">
			{#each selected as p, i (p.file.name + p.file.size + p.file.lastModified)}
				<li class="flex items-center gap-2.5 px-3.5 py-2" transition:fade={{ duration: 120 }}>
					<FileTypeIcon kind={p.kind} />
					<span class="flex-1 truncate text-[13px] text-text" title={p.file.name}
						>{p.file.name}</span
					>
					<span class="shrink-0 font-mono text-[11px] text-text-muted tabular-nums">
						{formatBytes(p.file.size)}
					</span>
					<button
						type="button"
						class="shrink-0 rounded-full p-0.5 text-text-muted hover:text-text active:translate-y-px"
						aria-label="Hapus {p.file.name}"
						onclick={() => remove(i)}
						disabled={uploads.submitting}
					>
						<X size={14} weight="bold" />
					</button>
				</li>
			{/each}
		</ul>
	{/if}

	<div class="flex items-center justify-between">
		<span class="text-xs text-text-muted">
			{#if selected.length > 0}
				{selected.length} file · {formatBytes(totalBytes)}
			{:else}
				Belum ada file dipilih
			{/if}
		</span>
		<button
			type="button"
			class="inline-flex items-center gap-2 rounded-full bg-accent px-4 py-2 text-sm font-medium text-accent-contrast transition-transform active:translate-y-px disabled:cursor-not-allowed disabled:opacity-50"
			disabled={selected.length === 0 || uploads.submitting}
			onclick={submit}
		>
			{uploads.submitting ? 'Mengirim…' : 'Unggah'}
		</button>
	</div>
</div>
