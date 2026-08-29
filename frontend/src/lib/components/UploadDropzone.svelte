<script lang="ts">
	import { ACCEPT_ATTR, MAX_FILES } from '$lib/config';
	import { formatBytes } from '$lib/utils/format';
	import { MAX_BYTES } from '$lib/config';
	import UploadSimple from 'phosphor-svelte/lib/UploadSimple';

	interface Props {
		disabled?: boolean;
		onfiles: (files: File[]) => void;
	}

	let { disabled = false, onfiles }: Props = $props();

	let dragging = $state(false);
	let input: HTMLInputElement;

	function pick(list: FileList | null | undefined) {
		if (!list || list.length === 0) return;
		onfiles(Array.from(list));
	}

	function onDrop(e: DragEvent) {
		e.preventDefault();
		dragging = false;
		if (disabled) return;
		pick(e.dataTransfer?.files);
	}

	function onKey(e: KeyboardEvent) {
		if (e.key === 'Enter' || e.key === ' ') {
			e.preventDefault();
			input.click();
		}
	}
</script>

<div
	class="flex flex-col items-center justify-center gap-2 rounded-xl border border-dashed px-6 py-10 text-center transition-colors duration-150"
	class:border-border-strong={!dragging}
	class:border-accent={dragging}
	class:bg-accent-soft={dragging}
	class:opacity-60={disabled}
	class:scale-[0.99]={dragging}
	role="button"
	tabindex={disabled ? -1 : 0}
	aria-disabled={disabled}
	aria-label="Pilih file untuk diunggah"
	ondragover={(e) => {
		e.preventDefault();
		if (!disabled) dragging = true;
	}}
	ondragleave={() => (dragging = false)}
	ondrop={onDrop}
	onclick={() => !disabled && input.click()}
	onkeydown={onKey}
>
	<UploadSimple size={22} weight="regular" class="text-text-muted" />
	<p class="text-sm text-text">
		Tarik file ke sini atau <span class="text-accent">klik untuk pilih</span>
	</p>
	<p class="text-xs text-text-muted">
		PDF, DOCX, XLSX, JPEG · maks {formatBytes(MAX_BYTES)} per file · {MAX_FILES} file per batch
	</p>

	<input
		bind:this={input}
		type="file"
		multiple
		accept={ACCEPT_ATTR}
		class="sr-only"
		{disabled}
		onchange={(e) => {
			pick(e.currentTarget.files);
			e.currentTarget.value = '';
		}}
	/>
</div>
