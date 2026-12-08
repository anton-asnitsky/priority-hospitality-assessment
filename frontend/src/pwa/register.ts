import { registerSW } from 'virtual:pwa-register';
import { setPendingUpdate } from './updates.ts';

/**
 * F-67: registers `/sw.js` (scope `/`). Loaded with a dynamic import after the first render, so workbox-window
 * stays outside the `/search` initial JS budget (ADR 0009 rule 7). A new version waits until the user accepts the
 * prompt; `updateSW(true)` then tells the waiting worker to take over and reloads the page once it does.
 */
export function registerServiceWorker(): void {
  if (!('serviceWorker' in navigator)) return;
  const updateSW = registerSW({
    immediate: true,
    onNeedRefresh() {
      setPendingUpdate(() => updateSW(true));
    },
    onRegisterError() {
      // Offline support is an enhancement: the app keeps working online without it.
    },
  });
}
