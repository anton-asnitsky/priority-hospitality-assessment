import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type * as ConnectionModule from './connection.ts';

/** A stand-in HubConnection that records what the module wires up and lets a test drive it. */
const hub = vi.hoisted(() => {
  const state = {
    url: '',
    options: {} as { accessTokenFactory?: () => string; transport?: number },
    delays: [] as number[],
    handlers: new Map<string, (message: unknown) => void>(),
    reconnecting: [] as (() => void)[],
    reconnected: [] as (() => void)[],
    closed: [] as (() => void)[],
    starts: 0,
    stops: 0,
    failNextStart: false,
  };
  return state;
});

vi.mock('@microsoft/signalr', () => {
  class HubConnectionBuilder {
    withUrl(url: string, options: typeof hub.options) {
      hub.url = url;
      hub.options = options;
      return this;
    }
    withAutomaticReconnect(delays: number[]) {
      hub.delays = delays;
      return this;
    }
    configureLogging() {
      return this;
    }
    build() {
      return {
        on: (name: string, handler: (message: unknown) => void) => hub.handlers.set(name, handler),
        onreconnecting: (callback: () => void) => hub.reconnecting.push(callback),
        onreconnected: (callback: () => void) => hub.reconnected.push(callback),
        onclose: (callback: () => void) => hub.closed.push(callback),
        start: () => {
          hub.starts += 1;
          if (hub.failNextStart) {
            hub.failNextStart = false;
            return Promise.reject(new Error('unreachable'));
          }
          return Promise.resolve();
        },
        stop: () => {
          hub.stops += 1;
          return Promise.resolve();
        },
      };
    }
  }
  return { HubConnectionBuilder, HttpTransportType: { WebSockets: 1 }, LogLevel: { None: 6 } };
});

// setup.ts replaces connectBookingsHub for the app tests; this file tests the real one.
const { connectBookingsHub, parseStatusChanged, HUB_PATH } =
  await vi.importActual<typeof ConnectionModule>('./connection.ts');

const ID = '0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d';

function handlers() {
  return { onChange: vi.fn(), onState: vi.fn(), onResync: vi.fn() };
}

beforeEach(() => {
  hub.handlers.clear();
  hub.reconnecting = [];
  hub.reconnected = [];
  hub.closed = [];
  hub.starts = 0;
  hub.stops = 0;
  hub.failNextStart = false;
});

afterEach(() => {
  vi.useRealTimers();
});

describe('parseStatusChanged', () => {
  it('accepts a well-formed message', () => {
    expect(parseStatusChanged({ bookingId: ID, status: 'Cancelled', version: 3 })).toEqual({
      bookingId: ID,
      status: 'Cancelled',
      version: 3,
    });
  });

  it.each([
    null,
    'text',
    { bookingId: '../guests', status: 'Cancelled', version: 1 },
    { bookingId: ID, status: '', version: 1 },
    { bookingId: ID, status: 'x'.repeat(33), version: 1 },
    { bookingId: ID, status: 'Cancelled', version: 0 },
    { bookingId: ID, status: 'Cancelled', version: 1.5 },
    { bookingId: ID, status: 'Cancelled', version: '2' },
  ])('rejects %j', (value) => {
    expect(parseStatusChanged(value)).toBeNull();
  });
});

describe('connectBookingsHub', () => {
  it('connects over WebSockets with the in-memory token and passes on valid pushes only', async () => {
    const h = handlers();
    await connectBookingsHub(h, () => 'token-1');

    expect(hub.url).toBe(HUB_PATH);
    expect(hub.options.transport).toBe(1);
    expect(hub.options.accessTokenFactory?.()).toBe('token-1');
    expect(hub.delays).toEqual([0, 2_000, 10_000, 30_000]);
    expect(h.onState.mock.calls).toEqual([['connecting'], ['connected']]);
    expect(h.onResync).not.toHaveBeenCalled();

    hub.handlers.get('BookingStatusChanged')?.({ bookingId: ID, status: 'Cancelled', version: 2 });
    hub.handlers.get('BookingStatusChanged')?.({ bookingId: 'nope', status: 'Cancelled', version: 2 });
    expect(h.onChange).toHaveBeenCalledTimes(1);
    expect(h.onChange).toHaveBeenCalledWith({ bookingId: ID, status: 'Cancelled', version: 2 });
  });

  it('reports reconnecting, and re-reads after reconnecting', async () => {
    const h = handlers();
    await connectBookingsHub(h, () => 'token-1');

    for (const callback of hub.reconnecting) callback();
    expect(h.onState).toHaveBeenLastCalledWith('reconnecting');
    for (const callback of hub.reconnected) callback();
    expect(h.onState).toHaveBeenLastCalledWith('connected');
    expect(h.onResync).toHaveBeenCalledTimes(1);
  });

  it('starts again 30 s after the connection closed, then re-reads', async () => {
    vi.useFakeTimers();
    const h = handlers();
    await connectBookingsHub(h, () => 'token-1');

    for (const callback of hub.closed) callback();
    expect(h.onState).toHaveBeenLastCalledWith('disconnected');
    await vi.advanceTimersByTimeAsync(30_000);

    expect(hub.starts).toBe(2);
    expect(h.onState).toHaveBeenLastCalledWith('connected');
    expect(h.onResync).toHaveBeenCalledTimes(1);
  });

  it('retries a first start that failed', async () => {
    vi.useFakeTimers();
    hub.failNextStart = true;
    const h = handlers();
    await connectBookingsHub(h, () => 'token-1');
    expect(h.onState).toHaveBeenLastCalledWith('disconnected');

    await vi.advanceTimersByTimeAsync(30_000);
    expect(hub.starts).toBe(2);
    expect(h.onState).toHaveBeenLastCalledWith('connected');
  });

  it('does not start again once stopped or signed out', async () => {
    vi.useFakeTimers();
    let token: string | null = 'token-1';
    const h = handlers();
    const connection = await connectBookingsHub(h, () => token);
    for (const callback of hub.closed) callback();
    token = null;
    await vi.advanceTimersByTimeAsync(30_000);
    expect(hub.starts).toBe(1);

    await connection.stop();
    for (const callback of hub.closed) callback();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(hub.starts).toBe(1);
    expect(hub.stops).toBe(1);
  });
});
