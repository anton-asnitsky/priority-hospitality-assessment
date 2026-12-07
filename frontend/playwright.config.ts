import { defineConfig, devices } from '@playwright/test';

/**
 * F-44 (B-19): Playwright journeys against the running stack (`docker compose up`), not a dev server, so they
 * exercise the real nginx, CSP, API and database. `E2E_BASE_URL` points elsewhere (default: the compose frontend).
 * Runs serially with one worker: the journeys sign in, and the token endpoint allows 5 sign-ins a minute per IP.
 */
export default defineConfig({
  testDir: 'e2e',
  testMatch: '**/*.e2e.ts',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: !!process.env.CI,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]] : 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:3000',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    // Optional: a preinstalled Chromium (sandboxes); CI installs Playwright's own.
    ...(process.env.PW_CHROMIUM_PATH ? { launchOptions: { executablePath: process.env.PW_CHROMIUM_PATH } } : {}),
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
