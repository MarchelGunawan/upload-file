<script lang="ts">
	import UploadForm from '$lib/components/UploadForm.svelte';
	import ShieldCheck from 'phosphor-svelte/lib/ShieldCheck';
</script>

<svelte:head>
	<title>Unggah File · GCS</title>
</svelte:head>

<main class="mx-auto flex min-h-[100dvh] max-w-xl flex-col justify-center gap-8 px-5 py-16">
	<header class="flex flex-col gap-3">
		<span
			class="inline-flex w-fit items-center gap-1.5 rounded-full bg-surface-sunken px-2.5 py-1 text-[11px] text-text-muted"
		>
			<ShieldCheck size={13} weight="fill" class="text-success" />
			Terenkripsi AES-256 sebelum meninggalkan server
		</span>
		<h1 class="text-2xl font-semibold tracking-tight text-text sm:text-3xl">
			Unggah file ke Google Cloud Storage
		</h1>
		<p class="max-w-[52ch] text-sm text-text-muted">
			Pilih satu batch berisi PDF, DOCX, XLSX, atau JPEG. Setiap file dienkripsi, diunggah bertahap,
			dan progresnya muncul di panel kanan bawah.
		</p>
	</header>

	<UploadForm />
</main>
