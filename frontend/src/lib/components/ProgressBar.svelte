<script lang="ts">
	import type { StatusTone } from '$lib/utils/status';

	interface Props {
		value?: number;
		indeterminate?: boolean;
		tone?: StatusTone;
	}

	let { value = 0, indeterminate = false, tone = 'accent' }: Props = $props();

	const fill: Record<StatusTone, string> = {
		neutral: 'var(--text-muted)',
		accent: 'var(--accent)',
		success: 'var(--success)',
		danger: 'var(--danger)'
	};
</script>

<div
	class="relative h-1 w-full overflow-hidden rounded-full bg-surface-sunken"
	role="progressbar"
	aria-valuemin={0}
	aria-valuemax={100}
	aria-valuenow={indeterminate ? undefined : Math.round(value)}
>
	{#if indeterminate}
		<span class="indeterminate absolute inset-y-0 w-2/5 rounded-full" style:background={fill[tone]}
		></span>
	{:else}
		<span
			class="absolute inset-y-0 left-0 rounded-full transition-[width] duration-300 ease-out"
			style:width="{Math.min(100, Math.max(0, value))}%"
			style:background={fill[tone]}
		></span>
	{/if}
</div>

<style>
	.indeterminate {
		animation: slide 1.4s ease-in-out infinite;
	}
	@keyframes slide {
		0% {
			left: -40%;
		}
		100% {
			left: 100%;
		}
	}
	@media (prefers-reduced-motion: reduce) {
		.indeterminate {
			animation: none;
			left: 0;
			width: 100%;
			opacity: 0.35;
		}
	}
</style>
