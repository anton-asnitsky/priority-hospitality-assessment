/**
 * F-66 (frontend.md section 6): the SignalR connection to `/hubs/bookings`. `@microsoft/signalr` is imported on demand,
 * so it stays out of the `/search` initial bundle (ADR 0009 rule 7) and loads only once someone signs in.
 */
import { isUuid } from '../shared/lib/ids.ts';

export type LiveState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

/** `BookingStatusChanged`: a signal, not data - the page re-reads the booking through the API. */
export interface BookingStatusChanged {
  readonly bookingId: string;
  readonly status: string;
  readonly version: number;
}

export interface LiveHandlers {
  /** A booking the signed-in user may see has changed. */
  readonly onChange: (change: BookingStatusChanged) => void;
  readonly onState: (state: LiveState) => void;
  /** Back after a gap: pushes may have been missed, so re-read everything shown. */
  readonly onResync: () => void;
}

export interface LiveConnection {
  readonly stop: () => Promise<void>;
}

export const HUB_PATH = '/hubs/bookings';

/** Retries after a lost connection (frontend.md section 6), then a new attempt every 30 s while signed in. */
const RECONNECT_DELAYS_MS = [0, 2_000, 10_000, 30_000];
const RESTART_DELAY_MS = 30_000;

/** Only well-formed messages reach the cache: the server is trusted, the wire is not checked by the types. */
export function parseStatusChanged(value: unknown): BookingStatusChanged | null {
  if (typeof value !== 'object' || value === null) return null;
  const { bookingId, status, version } = value as Record<string, unknown>;
  if (typeof bookingId !== 'string' || !isUuid(bookingId)) return null;
  if (typeof status !== 'string' || status.length === 0 || status.length > 32) return null;
  if (typeof version !== 'number' || !Number.isInteger(version) || version < 1) return null;
  return { bookingId, status, version };
}

/**
 * Connects with the in-memory token (ADR 0014: the browser WebSocket sends it as `access_token`, accepted on `/hubs/*`
 * only). The client reconnects by itself after a drop; if that gives up, or the first start fails, it starts again
 * every 30 s until `stop`.
 */
export async function connectBookingsHub(
  handlers: LiveHandlers,
  getToken: () => string | null,
): Promise<LiveConnection> {
  const signalR = await import('@microsoft/signalr');
  let stopped = false;
  // A call, not the variable: `stopped` changes across awaits, which control-flow narrowing does not see.
  const isStopped = () => stopped;
  let restartTimer: ReturnType<typeof setTimeout> | undefined;

  const connection = new signalR.HubConnectionBuilder()
    .withUrl(HUB_PATH, {
      accessTokenFactory: () => getToken() ?? '',
      transport: signalR.HttpTransportType.WebSockets,
    })
    .withAutomaticReconnect(RECONNECT_DELAYS_MS)
    // Connection problems show in the page's live status, not as console noise.
    .configureLogging(signalR.LogLevel.None)
    .build();

  connection.on('BookingStatusChanged', (message: unknown) => {
    const change = parseStatusChanged(message);
    if (change) handlers.onChange(change);
  });
  connection.onreconnecting(() => {
    handlers.onState('reconnecting');
  });
  connection.onreconnected(() => {
    handlers.onState('connected');
    handlers.onResync();
  });
  connection.onclose(() => {
    if (isStopped()) return;
    handlers.onState('disconnected');
    schedule(true);
  });

  function schedule(resync: boolean) {
    clearTimeout(restartTimer);
    restartTimer = setTimeout(() => void start(resync), RESTART_DELAY_MS);
  }

  async function start(resync: boolean) {
    if (isStopped() || !getToken()) return;
    handlers.onState('connecting');
    try {
      await connection.start();
      if (isStopped()) return;
      handlers.onState('connected');
      if (resync) handlers.onResync();
    } catch {
      if (isStopped()) return;
      handlers.onState('disconnected');
      schedule(true);
    }
  }

  await start(false);

  return {
    stop: async () => {
      stopped = true;
      clearTimeout(restartTimer);
      await connection.stop();
    },
  };
}
