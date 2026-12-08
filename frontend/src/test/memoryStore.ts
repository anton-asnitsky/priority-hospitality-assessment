import type { OfflineSnapshot, OfflineStore } from '../pwa/offlineStore.ts';

/** F-67: an in-memory stand-in for the IndexedDB store, so a test can look at and seed what the device saved. */
export function memoryStore(initial?: unknown): OfflineStore & { value: unknown } {
  const store = {
    value: initial,
    read: () => Promise.resolve(store.value),
    write: (snapshot: OfflineSnapshot) => {
      store.value = structuredClone(snapshot);
      return Promise.resolve();
    },
    clear: () => {
      store.value = undefined;
      return Promise.resolve();
    },
  };
  return store;
}
