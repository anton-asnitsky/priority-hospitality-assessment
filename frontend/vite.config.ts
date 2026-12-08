/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// F-01 scaffold. The dev server proxies /api (and /hubs, F-66) to the Booking API (http://localhost:5080),
// so the SPA always calls same-origin URLs, as it does behind nginx / YARP (ADR 0009, 0010).
export default defineConfig({
  plugins: [react()],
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
      ],
      // Regression floor a few points under the F-33 baseline (docs/quality/coverage.md).
      thresholds: { lines: 90, statements: 90, functions: 85, branches: 80 },
    },
  },
});
