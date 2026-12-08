import { hydrate, useQueryClient, type Query } from '@tanstack/react-query';
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { isApiError } from '../api/problem.ts';
import { useAuth } from '../features/auth/session.ts';
import { OfflineContext, type OfflineContextValue } from './context.ts';
import {
  indexedDbStore,
  parseSnapshot,
  type OfflineOwner,
  type OfflineSnapshot,
  type OfflineStore,
} from './offlineStore.ts';
import { useOnline } from './online.ts';
import { emptySnapshot, remove, toSaved, upsert, usable, usableWithoutSession } from './persistence.ts';

const defaultStore = indexedDbStore();

/** The query families the offline view puts into the cache; removed again when it ends. */
const SAVED_FAMILIES = [['booking'], ['guest']] as const;

/**
 * F-67 (frontend.md section 7): keeps a signed-in **guest's** own booking history and last viewed bookings in
 * IndexedDB, and shows them read-only when the browser is offline and nobody is signed in (the token is in memory
 * only, so a reload ends the session, RR-05). Staff and Admin pages are never saved (other guests' bookings).
 *
 * Saved data is deleted on sign-out, after an erasure and when a different user signs in; it is kept when the session
 * only expires, so the same guest can still open it offline. Every entry expires after 7 days.
 */
export function OfflineProvider({
  children,
  store = defaultStore,
}: {
  readonly children: ReactNode;
  readonly store?: OfflineStore;
}) {
  const client = useQueryClient();
  const { session, endReason } = useAuth();
  const online = useOnline();
  const [snapshot, setSnapshot] = useState<OfflineSnapshot | null>(null);
  const [ready, setReady] = useState(false);
  // The latest snapshot for the cache listener, and one write at a time, in order.
  const current = useRef<OfflineSnapshot | null>(null);
  const writes = useRef<Promise<unknown>>(Promise.resolve());

  const save = useCallback(
    (next: OfflineSnapshot | null) => {
      current.current = next;
      setSnapshot(next);
      writes.current = writes.current
        .then(() => (next && next.queries.length > 0 ? store.write(next) : store.clear()))
        .catch(() => undefined);
    },
    [store],
  );

  // Start-up: read what this device saved; anything unreadable or expired is deleted.
  useEffect(() => {
    let active = true;
    store
      .read()
      .then((value) => {
        if (!active) return;
        const saved = usable(parseSnapshot(value), Date.now());
        if (saved) {
          current.current = saved;
          setSnapshot(saved);
        } else if (value !== undefined) {
          void store.clear().catch(() => undefined);
        }
      })
      .catch(() => undefined)
      .finally(() => {
        if (active) setReady(true);
      });
    return () => {
      active = false;
    };
  }, [store]);

  const owner = useMemo<OfflineOwner | null>(
    () =>
      session?.role === 'Guest' && session.guestId ? { username: session.username, guestId: session.guestId } : null,
    [session],
  );

  // Sign-in: another user's saved data goes; the same guest gets their saved bookings back at once.
  useEffect(() => {
    if (!session || !ready) return;
    const saved = current.current;
    if (!saved) return;
    if (saved.owner.username !== owner?.username || saved.owner.guestId !== owner.guestId) {
      save(null);
      return;
    }
    hydrate(client, { mutations: [], queries: [...saved.queries] });
    // Shown at once, but re-read: the saved copy may be days old.
    for (const query of saved.queries) void client.invalidateQueries({ queryKey: query.queryKey, exact: true });
  }, [session, owner, ready, client, save]);

  // Sign-out and erasure delete the saved data; an expired session keeps it.
  useEffect(() => {
    if (!session && (endReason === 'signedOut' || endReason === 'erased') && current.current) save(null);
  }, [session, endReason, save]);

  // While a guest is signed in, every successful read of their bookings is saved.
  useEffect(() => {
    if (!owner) return undefined;
    return client.getQueryCache().subscribe((event) => {
      if (event.type !== 'updated') return;
      const previous = current.current;
      const base =
        previous?.owner.guestId === owner.guestId && previous.owner.username === owner.username
          ? previous
          : emptySnapshot(owner);
      if (event.action.type === 'success') {
        const saved = toSaved(client, event.query as Query, owner);
        if (saved) save(upsert(base, saved, Date.now()));
      } else if (event.action.type === 'error') {
        // Gone (404) or no longer the guest's (403): not kept for offline either.
        const error: unknown = event.action.error;
        if (isApiError(error) && (error.status === 404 || error.status === 403)) {
          if (base.queries.some((query) => query.queryHash === event.query.queryHash)) {
            save(remove(base, event.query.queryHash));
          }
        }
      }
    });
  }, [client, owner, save]);

  // Offline without a session: the saved bookings of the last 24 hours are put into the cache and shown read-only
  // (RR-27). Never right after a sign-out or erasure, which delete them.
  const ended = endReason === 'signedOut' || endReason === 'erased';
  const viewable = useMemo(
    () => (!session && !ended && !online && ready ? usableWithoutSession(snapshot) : null),
    [session, ended, online, ready, snapshot],
  );
  const offlineOwner = viewable?.owner ?? null;
  // During render, so the page's first render already has the data (hydrate only adds data newer than the cache's).
  useMemo(() => {
    if (viewable) hydrate(client, { mutations: [], queries: [...viewable.queries] });
  }, [viewable, client]);
  // Back online (or the saved data deleted): they leave the cache again, and the pages ask for a sign-in.
  useEffect(() => {
    if (!offlineOwner) return undefined;
    return () => {
      for (const queryKey of SAVED_FAMILIES) client.removeQueries({ queryKey });
    };
  }, [offlineOwner, client]);

  const forget = useCallback(async () => {
    save(null);
    await writes.current;
  }, [save]);

  const value = useMemo<OfflineContextValue>(
    () => ({ online, ready, offlineOwner, forget }),
    [online, ready, offlineOwner, forget],
  );
  return <OfflineContext value={value}>{children}</OfflineContext>;
}
