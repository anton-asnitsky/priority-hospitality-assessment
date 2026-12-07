/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// F-01 scaffold. The dev server proxies /api to the Booking API (http://localhost:5080),
// so the SPA always calls same-origin URLs, as it does behind nginx / YARP (ADR 0009, 0010).
export default defineConfig({
  plugins: [react()],
  server: {
    port: 3000,
    strictPort: true,
    proxy: {
      '/api': 'http://localhost:5080',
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
      reporter: ['text', 'html', 'lcov', 'cobertura'],
      reportsDirectory: './coverage',
      include: ['src/**/*.{ts,tsx}'],
      exclude: ['src/main.tsx', 'src/test/**', 'src/**/*.d.ts', 'src/api/generated/**'],
    },
  },
});
