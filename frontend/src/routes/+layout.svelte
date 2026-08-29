<script lang="ts">
	import '@fontsource-variable/geist';
	import '@fontsource-variable/geist-mono';
	import './layout.css';
	import favicon from '$lib/assets/favicon.svg';
	import ProgressDock from '$lib/components/ProgressDock.svelte';

	let { children } = $props();
</script>

<svelte:head><link rel="icon" href={favicon} /></svelte:head>

{@render children()}

<ProgressDock />
