import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it } from 'vitest';
import { GUEST1_ID } from '../test/server.ts';
import { indexedDbStore, parseSnapshot, SNAPSHOT_VERSION, type OfflineSnapshot } from './offlineStore.ts';

const query = {
  queryKey: ['booking', 'x'],
  queryHash: '["booking","x"]',
  state: { status: 'success', dataUpdatedAt: 1, data: { id: 'x' } },
};
const snapshot = {
  version: SNAPSHOT_VERSION,
  owner: { username: 'guest1', guestId: GUEST1_ID },
  queries: [query],
} as unknown as OfflineSnapshot;

describe('parseSnapshot', () => {
  it('accepts what the app writes', () => {
    expect(parseSnapshot(snapshot)).toEqual(snapshot);
  });

  it.each([
    ['nothing', undefined],
    ['another version', { ...snapshot, version: 2 }],
    ['no owner', { ...snapshot, owner: null }],
    ['an empty user name', { ...snapshot, owner: { username: '', guestId: GUEST1_ID } }],
    ['a guest id that is not a UUID', { ...snapshot, owner: { username: 'guest1', guestId: '../x' } }],
    ['queries that are not a list', { ...snapshot, queries: {} }],
    ['a failed query', { ...snapshot, queries: [{ ...query, state: { ...query.state, status: 'error' } }] }],
    ['a query without a key', { ...snapshot, queries: [{ ...query, queryKey: 'booking' }] }],
    ['a query without data', { ...snapshot, queries: [{ ...query, state: { status: 'success', dataUpdatedAt: 1 } }] }],
  ])('rejects %s', (_, value) => {
    expect(parseSnapshot(value)).toBeNull();
  });
});

describe('indexedDbStore', () => {
  it('writes, reads back and clears the one record', async () => {
    const store = indexedDbStore(new IDBFactory());
    expect(await store.read()).toBeUndefined();
    await store.write(snapshot);
    expect(await store.read()).toEqual(snapshot);
    await store.clear();
    expect(await store.read()).toBeUndefined();
  });

  it('fails cleanly without IndexedDB (jsdom, old browsers)', async () => {
    await expect(indexedDbStore().read()).rejects.toThrow('IndexedDB is not available');
  });
});
