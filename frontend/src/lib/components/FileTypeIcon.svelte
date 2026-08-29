<script lang="ts">
	import type { FileKind } from '$lib/config';
	import FilePdf from 'phosphor-svelte/lib/FilePdf';
	import FileDoc from 'phosphor-svelte/lib/FileDoc';
	import FileXls from 'phosphor-svelte/lib/FileXls';
	import FileImage from 'phosphor-svelte/lib/FileImage';

	interface Props {
		kind: FileKind;
		size?: number;
	}

	let { kind, size = 18 }: Props = $props();

	const map = {
		pdf: FilePdf,
		docx: FileDoc,
		xlsx: FileXls,
		jpeg: FileImage
	} as const;

	const Icon = $derived(map[kind]);
</script>

<Icon {size} weight="regular" class="shrink-0 text-text-muted" />
