import '@testing-library/jest-dom/vitest';
import { onlineManager } from '@tanstack/react-query';
import { cleanup } from '@testing-library/react';
import { afterAll, afterEach, beforeAll, vi } from 'vitest';
import { setAccessToken } from '../api/session.ts';
import '../i18n/index.ts';
import { fakeHub } from './fakeHub.ts';
import { server } from './server.ts';

// F-66: no WebSocket in jsdom; every test gets the fake hub (src/realtime/connection.test.ts tests the real module).
vi.mock('../realtime/connection.ts', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../realtime/connection.ts')>()),
  connectBookingsHub: (...args: Parameters<typeof fakeHub.connect>) => fakeHub.connect(...args),
}));

// AntD's responsive helpers read matchMedia, which jsdom does not implement.
Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: () => undefined,
    removeListener: () => undefined,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
    dispatchEvent: () => false,
  }),
});

// AntD Tabs measures its tab bar with ResizeObserver, which jsdom does not implement either.
class ResizeObserverStub {
  observe(): void {
    // jsdom has no layout, so there is nothing to observe.
  }
  unobserve(): void {
    // Nothing observed.
  }
  disconnect(): void {
    // Nothing observed.
  }
}
Object.defineProperty(window, 'ResizeObserver', { writable: true, value: ResizeObserverStub });

beforeAll(() => {
  server.listen({ onUnhandledFrame: 'error' });
});

afterEach(() => {
  cleanup();
  server.resetHandlers();
  setAccessToken(null);
  fakeHub.reset();
  // F-67: tests that go offline come back online for the next one.
  onlineManager.setOnline(true);
});

afterAll(() => {
  server.close();
});
