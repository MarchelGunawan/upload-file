<script lang="ts">
	import { downloadUrl } from '$lib/api/uploads';
	import type { UploadItem } from '$lib/types';
	import { uploads } from '$lib/stores/uploads.svelte';
	import { statusView } from '$lib/utils/status';
	import { truncateMiddle } from '$lib/utils/format';
	import ProgressBar from './ProgressBar.svelte';
	import FileTypeIcon from './FileTypeIcon.svelte';
	import CircleNotch from 'phosphor-svelte/lib/CircleNotch';
	import CheckCircle from 'phosphor-svelte/lib/CheckCircle';
	import WarningCircle from 'phosphor-svelte/lib/WarningCircle';
	import ArrowClockwise from 'phosphor-svelte/lib/ArrowClockwise';
	import DownloadSimple from 'phosphor-svelte/lib/DownloadSimple';
	import X from 'phosphor-svelte/lib/X';

	interface Props {
		item: UploadItem;
	}

	let { item }: Props = $props();

	const view = $derived(statusView(item));
	const showPercent = $derived(item.phase === 'sending' || item.status === 'uploading');
	const spinning = $derived(
		item.phase === 'server' &&
			(item.status === 'queued' || item.status === 'encrypting' || item.status === 'encrypted')
	);

	let downloading = $state(false);
	function onDownload() {
		// Endpoint API (bukan route SvelteKit): picu unduhan lewat anchor sementara.
		const a = document.createElement('a');
		a.href = downloadUrl(item.uploadId);
		a.rel = 'noopener';
		a.click();
		downloading = true;
		setTimeout(() => (downloading = false), 2000);
	}
</script>

<li class="flex flex-col gap-1.5 px-3.5 py-2.5">
	<div class="flex items-center gap-2.5">
		<FileTypeIcon kind={item.kind} />
		<span class="flex-1 truncate text-[13px] text-text" title={item.fileName}>
			{truncateMiddle(item.fileName, 34)}
		</span>

		<div class="flex shrink-0 items-center gap-1.5">
			{#if showPercent}
				<span class="font-mono text-xs text-text-muted tabular-nums">{item.progress}%</span>
			{:else if spinning}
				<CircleNotch size={15} weight="bold" class="spin text-text-muted" />
			{:else if item.status === 'completed'}
				<CheckCircle size={16} weight="fill" class="text-success" />
			{:else if item.status === 'failed'}
				<WarningCircle size={16} weight="fill" class="text-danger" />
			{/if}

			{#if item.status === 'completed'}
				<button
					type="button"
					class="inline-flex items-center gap-1 rounded-full px-1.5 py-0.5 text-xs text-accent hover:bg-accent-soft active:translate-y-px"
					onclick={onDownload}
				>
					{#if downloading}
						<CircleNotch size={13} weight="bold" class="spin" />
					{:else}
						<DownloadSimple size={13} weight="bold" />
					{/if}
					Unduh
				</button>
			{:else if item.status === 'failed'}
				<button
					type="button"
					class="inline-flex items-center gap-1 rounded-full px-1.5 py-0.5 text-xs text-accent hover:bg-accent-soft active:translate-y-px"
					onclick={() => uploads.retry(item.uploadId)}
				>
					<ArrowClockwise size={13} weight="bold" />
					Coba lagi
				</button>
			{/if}

			{#if item.status === 'completed' || item.status === 'failed'}
				<button
					type="button"
					class="rounded-full p-0.5 text-text-muted hover:text-text active:translate-y-px"
					aria-label="Sembunyikan {item.fileName}"
					onclick={() => uploads.dismiss(item.uploadId)}
				>
					<X size={13} weight="bold" />
				</button>
			{/if}
		</div>
	</div>

	<div class="flex items-center gap-2 pl-[26px]">
		<div class="flex-1">
			<ProgressBar value={item.progress} indeterminate={view.indeterminate} tone={view.tone} />
		</div>
	</div>

	<div class="flex items-center justify-between gap-2 pl-[26px]">
		<span
			class="text-[11px]"
			class:text-text-muted={view.tone === 'neutral' || view.tone === 'accent'}
			class:text-success={view.tone === 'success'}
			class:text-danger={view.tone === 'danger'}
		>
			{view.label}{#if item.status === 'failed' && item.attempt > 0}
				· percobaan {item.attempt}{/if}
		</span>
		{#if item.status === 'failed' && item.error}
			<span class="truncate text-[11px] text-danger/80" title={item.error}>{item.error}</span>
		{/if}
	</div>
</li>

<style>
	:global(.spin) {
		animation: spin 0.8s linear infinite;
	}
	@keyframes spin {
		to {
			transform: rotate(360deg);
		}
	}
</style>
