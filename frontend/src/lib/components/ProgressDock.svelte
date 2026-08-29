<script lang="ts">
	import { onMount } from 'svelte';
	import { fly, fade, slide } from 'svelte/transition';
	import { prefersReducedMotion } from 'svelte/motion';
	import { SS_DOCK_COLLAPSED, Z_DOCK } from '$lib/config';
	import { uploads } from '$lib/stores/uploads.svelte';
	import ProgressItem from './ProgressItem.svelte';
	import ProgressBar from './ProgressBar.svelte';
	import CaretDown from 'phosphor-svelte/lib/CaretDown';
	import X from 'phosphor-svelte/lib/X';
	import WifiSlash from 'phosphor-svelte/lib/WifiSlash';

	let collapsed = $state(false);

	onMount(() => {
		try {
			collapsed = sessionStorage.getItem(SS_DOCK_COLLAPSED) === '1';
		} catch {
			/* ignore */
		}
		uploads.start();
		return () => uploads.stop();
	});

	function toggle() {
		collapsed = !collapsed;
		try {
			sessionStorage.setItem(SS_DOCK_COLLAPSED, collapsed ? '1' : '0');
		} catch {
			/* ignore */
		}
	}

	const title = $derived.by(() => {
		if (uploads.activeCount > 0) return `Mengunggah ${uploads.activeCount} file`;
		if (uploads.hasFailures)
			return `${uploads.failedCount} gagal · ${uploads.completedCount} selesai`;
		return `${uploads.completedCount} file selesai`;
	});

	const flyParams = $derived(
		prefersReducedMotion.current ? { duration: 0 } : { y: 16, x: 8, duration: 200 }
	);
</script>

{#if uploads.items.length > 0}
	<section
		class="fixed right-4 bottom-4 left-4 flex max-h-[60vh] flex-col overflow-hidden rounded-xl border border-border bg-surface-elevated shadow-lg shadow-black/10 sm:left-auto sm:w-[380px]"
		style:z-index={Z_DOCK}
		transition:fly={flyParams}
		aria-label="Progres upload"
	>
		<header class="flex flex-col gap-2 border-b border-border px-3.5 py-2.5">
			<div class="flex items-center gap-2">
				<button
					type="button"
					class="flex flex-1 items-center gap-2 text-left active:translate-y-px"
					onclick={toggle}
					aria-expanded={!collapsed}
				>
					<CaretDown
						size={14}
						weight="bold"
						class="text-text-muted transition-transform duration-200 {collapsed
							? '-rotate-90'
							: ''}"
					/>
					<span
						class="text-[13px] font-medium"
						class:text-danger={uploads.activeCount === 0 && uploads.hasFailures}
					>
						{title}
					</span>
				</button>

				{#if uploads.activeCount > 0}
					<span class="font-mono text-xs text-text-muted tabular-nums">{uploads.overallPct}%</span>
				{/if}

				{#if uploads.allDone}
					<button
						type="button"
						class="rounded-full p-1 text-text-muted hover:text-text active:translate-y-px"
						aria-label="Tutup panel"
						onclick={() => uploads.dismissAll()}
					>
						<X size={14} weight="bold" />
					</button>
				{/if}
			</div>

			{#if uploads.activeCount > 0}
				<ProgressBar value={uploads.overallPct} tone="accent" />
			{/if}

			{#if uploads.reconnecting}
				<p class="flex items-center gap-1.5 text-[11px] text-text-muted" transition:fade>
					<WifiSlash size={12} weight="bold" />
					Menyambung ulang ke server…
				</p>
			{/if}
		</header>

		{#if !collapsed}
			<div transition:slide={{ duration: prefersReducedMotion.current ? 0 : 160 }}>
				<ul class="divide-y divide-border overflow-y-auto" style:max-height="42vh">
					{#each uploads.items as item (item.uploadId)}
						<div transition:fade={{ duration: prefersReducedMotion.current ? 0 : 140 }}>
							<ProgressItem {item} />
						</div>
					{/each}
				</ul>

				{#if uploads.hasTerminal}
					<footer class="flex items-center justify-end gap-3 border-t border-border px-3.5 py-2">
						{#if uploads.hasFailures}
							<button
								type="button"
								class="text-xs text-accent hover:underline active:translate-y-px"
								onclick={() => uploads.retryAllFailed()}
							>
								Coba lagi yang gagal
							</button>
						{/if}
						{#if uploads.completedCount > 0}
							<button
								type="button"
								class="text-xs text-text-muted hover:text-text active:translate-y-px"
								onclick={() => uploads.clearCompleted()}
							>
								Bersihkan yang selesai
							</button>
						{/if}
					</footer>
				{/if}
			</div>
		{/if}
	</section>
{/if}
