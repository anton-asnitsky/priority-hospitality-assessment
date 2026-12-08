import { QueryClient } from '@tanstack/react-query';
import { describe, expect, it } from 'vitest';
import { demoBooking, GUEST1_ID } from '../test/server.ts';
import type { SavedQuery } from './offlineStore.ts';
import {
  emptySnapshot,
  isSaveable,
  MAX_AGE_MS,
  MAX_BOOKINGS,
  prune,
  remove,
  toSaved,
  upsert,
  usable,
} from './persistence.ts';

const owner = { username: 'guest1', guestId: GUEST1_ID };
const OTHER_GUEST = '0193f1c2-8d4e-7b3a-9f10-000000000002';
const NOW = 1_800_000_000_000;

function bookingId(n: number): string {
  return `0194a2d7-3b1e-7f4c-a5d6-${String(n).padStart(12, '0')}`;
}

function saved(queryKey: readonly unknown[], dataUpdatedAt: number, data: unknown = {}): SavedQuery {
  return {
    queryKey,
    queryHash: JSON.stringify(queryKey),
    state: {
      data,
      dataUpdateCount: 1,
      dataUpdatedAt,
      error: null,
      errorUpdateCount: 0,
      errorUpdatedAt: 0,
      fetchFailureCount: 0,
      fetchFailureReason: null,
      fetchMeta: null,
      isInvalidated: false,
      status: 'success',
      fetchStatus: 'idle',
    },
  } as SavedQuery;
}

describe('isSaveable', () => {
  it("keeps the owner's own bookings and history only", () => {
    expect(isSaveable(['booking', bookingId(1)], demoBooking(bookingId(1)), owner)).toBe(true);
    expect(isSaveable(['booking', bookingId(1)], { ...demoBooking(bookingId(1)), guestId: OTHER_GUEST }, owner)).toBe(
      false,
    );
    expect(isSaveable(['guest', GUEST1_ID, 'bookings', { pageSize: 100 }], { pages: [] }, owner)).toBe(true);
    expect(isSaveable(['guest', GUEST1_ID, 'bookings'], {}, owner)).toBe(false);
    expect(isSaveable(['guest', OTHER_GUEST, 'bookings'], {}, owner)).toBe(false);
    expect(isSaveable(['availability', '2099-01-10', '2099-01-13', ''], {}, owner)).toBe(false);
    expect(isSaveable(['booking'], demoBooking(bookingId(1)), owner)).toBe(false);
    expect(isSaveable(['booking', bookingId(1)], null, owner)).toBe(false);
    // F-70: dietary restrictions are special-category data (T-20) and never stored on the device.
    expect(
      isSaveable(['guest', GUEST1_ID, 'preferences'], { guestId: GUEST1_ID, dietaryRestrictions: [] }, owner),
    ).toBe(false);
  });
});

describe('toSaved', () => {
  it('saves a successful query of the owner and nothing else', () => {
    const client = new QueryClient();
    client.setQueryData(['booking', bookingId(1)], demoBooking(bookingId(1)));
    client.setQueryData(['availability', 'a', 'b', ''], { rooms: [] });
    const cache = client.getQueryCache();

    const bookingQuery = cache.find({ queryKey: ['booking', bookingId(1)] });
    const availabilityQuery = cache.find({ queryKey: ['availability', 'a', 'b', ''] });
    if (!bookingQuery || !availabilityQuery) throw new Error('queries missing');
    const booking = toSaved(client, bookingQuery, owner);
    expect(booking?.queryKey).toEqual(['booking', bookingId(1)]);
    expect(booking?.state.data).toEqual(demoBooking(bookingId(1)));
    expect(toSaved(client, availabilityQuery, owner)).toBeNull();
  });
});

describe('prune', () => {
  it(`keeps the ${String(MAX_BOOKINGS)} newest bookings and the history`, () => {
    const bookings = Array.from({ length: 7 }, (_, i) => saved(['booking', bookingId(i)], NOW - i * 1000));
    const history = saved(['guest', GUEST1_ID, 'bookings'], NOW - 60_000, { pages: [] });
    const kept = prune([...bookings, history], NOW);
    expect(kept.map((query) => query.queryKey[1])).toEqual([0, 1, 2, 3, 4].map(bookingId).concat(GUEST1_ID));
  });

  it('drops anything older than 7 days', () => {
    const kept = prune(
      [saved(['booking', bookingId(1)], NOW - MAX_AGE_MS), saved(['booking', bookingId(2)], NOW - MAX_AGE_MS - 1)],
      NOW,
    );
    expect(kept.map((query) => query.queryKey[1])).toEqual([bookingId(1)]);
  });

  it('distrusts a saved time in the future', () => {
    expect(prune([saved(['booking', bookingId(1)], NOW + 60 * 60 * 1000)], NOW)).toEqual([]);
  });
});

describe('snapshot updates', () => {
  it('replaces an entry with the same key, removes one, and is unusable once empty or expired', () => {
    let snapshot = upsert(
      emptySnapshot(owner),
      saved(['booking', bookingId(1)], NOW - 10, demoBooking(bookingId(1))),
      NOW,
    );
    const fresh = { ...demoBooking(bookingId(1)), status: 'Cancelled' };
    snapshot = upsert(snapshot, saved(['booking', bookingId(1)], NOW, fresh), NOW);
    expect(snapshot.queries).toHaveLength(1);
    expect(snapshot.queries[0]?.state.data).toEqual(fresh);

    expect(usable(snapshot, NOW)).toEqual(snapshot);
    expect(usable(snapshot, NOW + MAX_AGE_MS + 1)).toBeNull();
    expect(usable(remove(snapshot, JSON.stringify(['booking', bookingId(1)])), NOW)).toBeNull();
    expect(usable(null, NOW)).toBeNull();
    // A record holding something the rules would never save is not shown.
    const foreign = upsert(emptySnapshot(owner), saved(['availability', 'a', 'b', ''], NOW), NOW);
    expect(usable(foreign, NOW)).toBeNull();
  });
});
