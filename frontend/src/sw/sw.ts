/**
 * F-67 service worker (frontend.md section 7, threat model T-27..T-30). Built by vite-plugin-pwa
 * (`injectManifest`) from this file; Workbox fills `self.__WB_MANIFEST` with the hashed build assets.
 *
 * - The app shell (JS, CSS, lazy page and locale chunks, icons, manifest) is precached.
 * - `index.html` is NOT precached: every navigation goes to the network first, so the per-response CSP style
 *   nonce (D-14) stays fresh. The latest copy is kept under one key and served only when the network fails.
 * - `/api/`, `/hubs/` and `/healthz` are never handled here: API answers are per user and `no-store` (T-28).
 * - A new version waits until the page asks it to take over (the "New version available" prompt).
 */
import { cleanupOutdatedCaches, precacheAndRoute, type PrecacheEntry } from 'workbox-precaching';
import { NavigationRoute, registerRoute } from 'workbox-routing';
import { NetworkFirst } from 'workbox-strategies';

declare const self: ServiceWorkerGlobalScope & { __WB_MANIFEST: (string | PrecacheEntry)[] };

/** One cache entry for the shell document, whatever SPA route it was loaded for. */
const SHELL_CACHE = 'grand-hotel-shell';
const SHELL_KEY = '/index.html';
/** Paths that are never the SPA shell: the API, the SignalR hub and the static tier's health check. */
const NOT_SHELL = [/^\/api\//, /^\/hubs\//, /^\/healthz$/];

cleanupOutdatedCaches();
precacheAndRoute(self.__WB_MANIFEST);

/**
 * Only the SPA's own index.html may become the saved shell: a complete 200 HTML answer, not redirected, carrying the
 * frontend nginx's CSP with a style nonce (D-14). Any other same-origin HTML page never replaces it.
 */
function isShell(response: Response): boolean {
  return (
    response.status === 200 &&
    !response.redirected &&
    (response.headers.get('Content-Type') ?? '').startsWith('text/html') &&
    /style-src 'self' 'nonce-[0-9a-f]{32}'/.test(response.headers.get('Content-Security-Policy') ?? '')
  );
}

// The page that installed the worker was loaded before it existed, so the shell is saved once here: a reload while
// offline must already find it. Its CSP header and nonce meta tag come from the same response, so they still match.
self.addEventListener('install', (event: ExtendableEvent) => {
  event.waitUntil(
    (async () => {
      try {
        const response = await fetch('/', { cache: 'no-store', credentials: 'same-origin' });
        if (isShell(response)) await (await caches.open(SHELL_CACHE)).put(SHELL_KEY, response);
      } catch {
        // Offline during install: the first online navigation saves the shell instead.
      }
    })(),
  );
});

registerRoute(
  new NavigationRoute(
    new NetworkFirst({
      cacheName: SHELL_CACHE,
      // Offline should not mean a long wait: after 4 s the saved shell is used.
      networkTimeoutSeconds: 4,
      plugins: [
        {
          cacheKeyWillBeUsed: () => Promise.resolve(SHELL_KEY),
          cacheWillUpdate: ({ response }) => Promise.resolve(isShell(response) ? response : null),
        },
      ],
    }),
    { denylist: NOT_SHELL },
  ),
);

self.addEventListener('message', (event: ExtendableMessageEvent) => {
  // Sent by workbox-window when the user accepts the update prompt; only from our own pages.
  if (event.origin && event.origin !== self.location.origin) return;
  if ((event.data as { type?: unknown } | null)?.type === 'SKIP_WAITING') void self.skipWaiting();
});
