import { onlineManager } from '@tanstack/react-query';
import { useSyncExternalStore } from 'react';

/**
 * F-67: one source of truth for "online", shared with TanStack Query (queries pause while offline). TanStack starts
 * from "online" and only follows the browser's `online` / `offline` events, so a page opened while offline is
 * synchronised from `navigator.onLine` once at start-up.
 */
export function syncOnlineFromNavigator(): void {
  if (typeof navigator !== 'undefined' && typeof navigator.onLine === 'boolean') {
    onlineManager.setOnline(navigator.onLine);
  }
}

const subscribe = (listener: () => void) => onlineManager.subscribe(listener);
const isOnline = () => onlineManager.isOnline();

/** Whether the browser has a connection; mutations and sign-in are unavailable while it does not. */
export function useOnline(): boolean {
  return useSyncExternalStore(subscribe, isOnline, () => true);
}
