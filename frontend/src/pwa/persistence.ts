/**
 * F-67 rules for what a guest's device keeps (frontend.md section 7, threat model T-28, RR-07): the guest's own
 * booking history and the last {@link MAX_BOOKINGS} bookings they opened, each for at most {@link MAX_AGE_MS}.
 * Pure functions over the snapshot, so the rules are tested without IndexedDB or React.
 */
import { dehydrate, type Query, type QueryClient } from '@tanstack/react-query';
import type { Booking } from '../api/generated/model/index.ts';
import { SNAPSHOT_VERSION, type OfflineOwner, type OfflineSnapshot, type SavedQuery } from './offlineStore.ts';

export const MAX_BOOKINGS = 5;
export const MAX_AGE_MS = 7 * 24 * 60 * 60 * 1000;

function isOwnBooking(data: unknown, owner: OfflineOwner): data is Booking {
  return typeof data === 'object' && data !== null && (data as Partial<Booking>).guestId === owner.guestId;
}

/** `['booking', id]` of the owner's booking, or `['guest', ownerId, 'bookings', ...]`: nothing else is saved. */
export function isSaveable(queryKey: readonly unknown[], data: unknown, owner: OfflineOwner): boolean {
  if (queryKey[0] === 'booking' && queryKey.length === 2) return isOwnBooking(data, owner);
  return queryKey[0] === 'guest' && queryKey[1] === owner.guestId && queryKey[2] === 'bookings';
}

/** The query in its saved form, or null when it is not one the device may keep. */
export function toSaved(client: QueryClient, query: Query, owner: OfflineOwner): SavedQuery | null {
  if (query.state.status !== 'success' || !isSaveable(query.queryKey, query.state.data, owner)) return null;
  const [saved] = dehydrate(client, { shouldDehydrateQuery: (candidate) => candidate === query }).queries;
  return saved ?? null;
}

/** Drops entries older than the maximum age and all but the newest bookings. */
export function prune(queries: readonly SavedQuery[], now: number): SavedQuery[] {
  const fresh = queries.filter((query) => now - query.state.dataUpdatedAt <= MAX_AGE_MS);
  const newestBookings = new Set(
    fresh
      .filter((query) => query.queryKey[0] === 'booking')
      .sort((a, b) => b.state.dataUpdatedAt - a.state.dataUpdatedAt)
      .slice(0, MAX_BOOKINGS)
      .map((query) => query.queryHash),
  );
  return fresh.filter((query) => query.queryKey[0] !== 'booking' || newestBookings.has(query.queryHash));
}

export function emptySnapshot(owner: OfflineOwner): OfflineSnapshot {
  return { version: SNAPSHOT_VERSION, owner, queries: [] };
}

/** Adds or replaces one saved query. */
export function upsert(snapshot: OfflineSnapshot, saved: SavedQuery, now: number): OfflineSnapshot {
  const others = snapshot.queries.filter((query) => query.queryHash !== saved.queryHash);
  return { ...snapshot, queries: prune([...others, saved], now) };
}

/** Removes one saved query (the booking is gone, or the guest may no longer see it). */
export function remove(snapshot: OfflineSnapshot, queryHash: string): OfflineSnapshot {
  return { ...snapshot, queries: snapshot.queries.filter((query) => query.queryHash !== queryHash) };
}

/** The snapshot without expired entries, or null when nothing in it may be shown any more. */
export function usable(snapshot: OfflineSnapshot | null, now: number): OfflineSnapshot | null {
  if (!snapshot) return null;
  const queries = prune(snapshot.queries, now);
  return queries.length > 0 ? { ...snapshot, queries } : null;
}
