import type { Handle } from '@sveltejs/kit';

/**
 * Proxy request `/api/*` (REST) dan `/hubs/*` (SignalR) ke backend .NET.
 *
 * Saat `vite dev` proxy diurus oleh `vite.config.ts`. Saat build produksi (adapter-node,
 * di Docker) tidak ada Vite — hook ini yang meneruskan request supaya frontend tetap
 * single-origin (tanpa CORS). Target diatur lewat env `API_PROXY_TARGET`
 * (default `http://backend:8080`, nama service di docker-compose).
 *
 * Hub SignalR pakai transport SSE + long polling (bukan WebSocket) justru supaya lewat
 * proxy `fetch` ini apa adanya — respons `text/event-stream` di-stream balik ke browser.
 *
 * Catatan CSRF: request SignalR (`text/plain`) & upload multipart kena cek cross-site
 * SvelteKit. Aman karena hub/API selalu same-origin dengan halaman — asal env `ORIGIN`
 * di adapter-node cocok dengan URL yang dilihat browser (lihat docker-compose).
 */
const API_TARGET = (process.env.API_PROXY_TARGET ?? 'http://backend:8080').replace(/\/$/, '');

export const handle: Handle = async ({ event, resolve }) => {
	if (event.url.pathname.startsWith('/api') || event.url.pathname.startsWith('/hubs')) {
		const target = `${API_TARGET}${event.url.pathname}${event.url.search}`;

		const headers = new Headers(event.request.headers);
		headers.delete('host');
		headers.delete('connection');
		headers.delete('expect'); // undici fetch menolak `Expect: 100-continue`

		const method = event.request.method;
		const hasBody = method !== 'GET' && method !== 'HEAD';

		const init: RequestInit = {
			method,
			headers,
			redirect: 'manual'
		};
		if (hasBody) {
			init.body = event.request.body;
			// undici butuh flag ini untuk streaming request body (upload besar).
			Reflect.set(init, 'duplex', 'half');
		}

		try {
			const upstream = await fetch(target, init);
			// Header respons undici bersifat immutable; adapter-node menambah header ke
			// respons ini setelah handle() (mis. content-length) → `TypeError: immutable`.
			// Bungkus ulang dengan Headers yang bisa diubah. `upstream.body` tetap stream
			// (penting untuk SSE hub — respons di-relay tanpa dibuffer).
			return new Response(upstream.body, {
				status: upstream.status,
				statusText: upstream.statusText,
				headers: new Headers(upstream.headers)
			});
		} catch (err) {
			console.error(`[api-proxy] gagal meneruskan ${method} ${target}:`, err);
			return new Response('Bad gateway — backend tidak dapat dihubungi.', { status: 502 });
		}
	}

	return resolve(event);
};
