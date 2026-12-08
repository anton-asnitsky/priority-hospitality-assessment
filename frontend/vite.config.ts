/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { VitePWA } from 'vite-plugin-pwa';

// F-01 scaffold. The dev server proxies /api (and /hubs, F-66) to the Booking API (http://localhost:5080),
// so the SPA always calls same-origin URLs, as it does behind nginx / YARP (ADR 0009, 0010).
export default defineConfig({
  plugins: [
    react(),
    // F-67 (frontend.md section 7): installable PWA. Our own service worker (src/sw/sw.ts, injectManifest) so its
    // rules are explicit and reviewable: precache the hashed shell, network-first index.html (fresh CSP nonce,
    // D-14), never /api or /hubs. Registration is ours too (src/pwa/register.ts, lazy), with an update prompt.
    VitePWA({
      strategies: 'injectManifest',
      srcDir: 'src/sw',
      filename: 'sw.ts',
      registerType: 'prompt',
      // The icons are already in the precache glob; listing them twice would duplicate the entries.
      includeManifestIcons: false,
      injectRegister: false,
      manifest: {
        id: '/',
        name: 'Grand Hotel',
        short_name: 'Grand Hotel',
        description: 'Find a room and manage your Grand Hotel bookings.',
        lang: 'en',
        dir: 'ltr',
        start_url: '/search',
        scope: '/',
        display: 'standalone',
        theme_color: '#1f3a5f',
        background_color: '#ffffff',
        icons: [
          { src: '/pwa-192x192.png', sizes: '192x192', type: 'image/png' },
          { src: '/pwa-512x512.png', sizes: '512x512', type: 'image/png' },
          { src: '/maskable-512x512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      injectManifest: {
        // index.html is fetched network-first by the worker, never precached; source maps are not needed offline.
        globPatterns: ['**/*.{js,css,svg,png,webmanifest}'],
        globIgnores: ['**/*.map', 'index.html'],
      },
      // The dev server has no service worker: offline support is checked against the built image (E2E).
      devOptions: { enabled: false },
    }),
  ],
  server: {
    port: 3000,
    strictPort: true,
    proxy: {
      '/api': 'http://localhost:5080',
      // F-66: the SignalR hub, over WebSockets.
      '/hubs': { target: 'http://localhost:5080', ws: true },
    },
  },
  build: {
    sourcemap: true,
    // scripts/check-bundle.ts reads the manifest to measure the /search budget.
    manifest: true,
  },
  test: {
    environment: 'jsdom',
    globals: false,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    coverage: {
      provider: 'v8',
      // json-summary feeds the CI job summary; cobertura matches the backend report format (F-33).
      reporter: ['text', 'html', 'lcov', 'cobertura', 'json-summary'],
      reportsDirectory: './coverage',
      include: ['src/**/*.{ts,tsx}'],
      exclude: [
        'src/main.tsx',
        'src/test/**',
        'src/**/*.d.ts',
        'src/**/*.d.css.ts',
        'src/api/generated/**',
        'src/api/generated-analytics/**',
        'src/api/generated-loyalty/**',
      ],
      // Regression floor a few points under the F-33 baseline (docs/quality/coverage.md).
      thresholds: { lines: 90, statements: 90, functions: 85, branches: 80 },
    },
  },
});
