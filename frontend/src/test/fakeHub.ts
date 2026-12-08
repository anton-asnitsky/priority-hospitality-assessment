import type { BookingStatusChanged, LiveHandlers, LiveState } from '../realtime/connection.ts';

/**
 * Stands in for the SignalR connection in unit tests (set up in `setup.ts`): records connects and stops, and lets a
 * test push a change, move the state or simulate a reconnect, as the hub would.
 */
class FakeHub {
  private handlers: LiveHandlers | null = null;
  connects = 0;
  stops = 0;
  token: string | null = null;
  /** The state a connect reports; `disconnected` simulates a hub that cannot be reached. */
  initialState: LiveState = 'connected';

  connect(handlers: LiveHandlers, getToken: () => string | null) {
    this.handlers = handlers;
    this.connects += 1;
    this.token = getToken();
    handlers.onState(this.initialState);
    return Promise.resolve({
      stop: () => {
        this.stops += 1;
        if (this.handlers === handlers) this.handlers = null;
        return Promise.resolve();
      },
    });
  }

  get connected(): boolean {
    return this.handlers !== null;
  }

  push(change: BookingStatusChanged) {
    this.handlers?.onChange(change);
  }

  state(state: LiveState) {
    this.handlers?.onState(state);
  }

  reconnected() {
    this.handlers?.onState('connected');
    this.handlers?.onResync();
  }

  reset() {
    this.handlers = null;
    this.connects = 0;
    this.stops = 0;
    this.token = null;
    this.initialState = 'connected';
  }
}

export const fakeHub = new FakeHub();
