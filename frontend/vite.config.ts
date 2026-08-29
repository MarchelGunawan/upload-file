import tailwindcss from '@tailwindcss/vite';
import { defineConfig } from 'vitest/config';
import { playwright } from '@vitest/browser-playwright';
import adapter from '@sveltejs/adapter-node';
import { sveltekit } from '@sveltejs/kit/vite';

export default defineConfig({
	server: {
		// Backend .NET jalan di profil "http" (lihat backend/Properties/launchSettings.json).
		// Proxy menghindari CORS + HTTPS redirect saat development. Semua fetch pakai path /api relatif.
		proxy: {
			'/api': {
				target: 'http://localhost:5111',
				changeOrigin: true
			},
			// Hub SignalR progress. `ws: true` tak dipakai sekarang (transport SSE + long
			// polling) tapi aman dibiarkan kalau nanti WebSocket diaktifkan.
			'/hubs': {
				target: 'http://localhost:5111',
				changeOrigin: true,
				ws: true
			}
		}
	},
	plugins: [
		tailwindcss(),
		sveltekit({
			compilerOptions: {
				// Force runes mode for the project, except for libraries. Can be removed in svelte 6.
				runes: ({ filename }) =>
					filename.split(/[/\\]/).includes('node_modules') ? undefined : true
			},

			// adapter-node: build jadi Node server (build/index.js) untuk deploy Docker.
			// Request /api diproxy ke backend .NET lewat src/hooks.server.ts.
			// CSRF origin-check tetap aktif — set env ORIGIN di compose agar cocok
			// dengan URL yang dilihat browser (kalau tidak, upload multipart ditolak
			// "cross-site" karena adapter-node menganggap protokol default https).
			adapter: adapter()
		})
	],
	test: {
		expect: { requireAssertions: true },
		projects: [
			{
				extends: './vite.config.ts',
				test: {
					name: 'client',
					browser: {
						enabled: true,
						provider: playwright(),
						instances: [{ browser: 'chromium', headless: true }]
					},
					include: ['src/**/*.svelte.{test,spec}.{js,ts}'],
					exclude: ['src/lib/server/**']
				}
			},

			{
				extends: './vite.config.ts',
				test: {
					name: 'server',
					environment: 'node',
					include: ['src/**/*.{test,spec}.{js,ts}'],
					exclude: ['src/**/*.svelte.{test,spec}.{js,ts}']
				}
			}
		]
	}
});
