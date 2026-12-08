/**
 * F-67 (frontend.md section 7, threat model T-28): the one IndexedDB record that holds a guest's saved bookings.
 * Never a token, never e-mail or phone (the booking API returns neither). Everything read back is validated, so a
 * corrupt or foreign record is dropped instead of reaching the query cache.
 */
import type { DehydratedState } from '@tanstack/react-query';
import { isUuid } from '../shared/lib/ids.ts';

export const OFFLINE_DB = 'grand-hotel-offline';
const STORE = 'snapshot';
const KEY = 'current';
export const SNAPSHOT_VERSION = 1;

export interface OfflineOwner {
  readonly username: string;
  readonly guestId: string;
}

export type SavedQuery = DehydratedState['queries'][number];

export interface OfflineSnapshot {
  readonly version: typeof SNAPSHOT_VERSION;
  readonly owner: OfflineOwner;
  readonly queries: readonly SavedQuery[];
}

export interface OfflineStore {
  read(): Promise<unknown>;
  write(snapshot: OfflineSnapshot): Promise<void>;
  clear(): Promise<void>;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function isSavedQuery(value: unknown): value is SavedQuery {
  if (!isRecord(value) || !Array.isArray(value.queryKey) || typeof value.queryHash !== 'string') return false;
  const state = value.state;
  return isRecord(state) && state.status === 'success' && typeof state.dataUpdatedAt === 'number' && 'data' in state;
}

/** The record as written by this version of the app, or null. */
export function parseSnapshot(value: unknown): OfflineSnapshot | null {
  if (!isRecord(value) || value.version !== SNAPSHOT_VERSION) return null;
  const owner = value.owner;
  if (!isRecord(owner) || typeof owner.username !== 'string' || owner.username === '') return null;
  if (typeof owner.guestId !== 'string' || !isUuid(owner.guestId)) return null;
  if (!Array.isArray(value.queries) || !value.queries.every(isSavedQuery)) return null;
  return {
    version: SNAPSHOT_VERSION,
    owner: { username: owner.username, guestId: owner.guestId },
    queries: value.queries,
  };
}

function request<T>(req: IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    req.onsuccess = () => {
      resolve(req.result);
    };
    req.onerror = () => {
      reject(req.error ?? new Error('IndexedDB request failed'));
    };
  });
}

/** The browser's IndexedDB; every call opens and closes the database, so a deleted database is never held open. */
export function indexedDbStore(factory?: IDBFactory): OfflineStore {
  const open = async (): Promise<IDBDatabase> => {
    // Looked up per call: tests install a fake IndexedDB after this module has loaded.
    const idb = factory ?? (typeof indexedDB === 'undefined' ? undefined : indexedDB);
    if (!idb) throw new Error('IndexedDB is not available');
    const req = idb.open(OFFLINE_DB, 1);
    req.onupgradeneeded = () => {
      req.result.createObjectStore(STORE);
    };
    return request(req);
  };
  const run = async <T>(mode: IDBTransactionMode, work: (store: IDBObjectStore) => IDBRequest<T>): Promise<T> => {
    const db = await open();
    try {
      return await request(work(db.transaction(STORE, mode).objectStore(STORE)));
    } finally {
      db.close();
    }
  };
  return {
    read: () => run('readonly', (store) => store.get(KEY) as IDBRequest<unknown>),
    write: async (snapshot) => {
      await run('readwrite', (store) => store.put(snapshot, KEY));
    },
    clear: async () => {
      await run('readwrite', (store) => store.delete(KEY));
    },
  };
}
