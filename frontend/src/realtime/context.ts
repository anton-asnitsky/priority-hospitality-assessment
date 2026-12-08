import { createContext, useContext, useEffect, useRef } from 'react';
import type { BookingStatusChanged, LiveState } from './connection.ts';

export interface RealtimeContextValue {
  /** `null` when signed out: there is no connection to show. */
  readonly state: LiveState | null;
  /** Listens to pushes after the cache was invalidated; returns the unsubscribe function. */
  readonly subscribe: (listener: (change: BookingStatusChanged) => void) => () => void;
}

export const RealtimeContext = createContext<RealtimeContextValue>({
  state: null,
  subscribe: () => () => undefined,
});

export function useRealtime(): RealtimeContextValue {
  return useContext(RealtimeContext);
}

/** Calls `listener` for every push about `bookingId` (always the latest listener, without resubscribing). */
export function useBookingChanged(bookingId: string, listener: (change: BookingStatusChanged) => void): void {
  const { subscribe } = useRealtime();
  const latest = useRef(listener);
  useEffect(() => {
    latest.current = listener;
  });
  useEffect(
    () =>
      subscribe((change) => {
        if (change.bookingId === bookingId) latest.current(change);
      }),
    [subscribe, bookingId],
  );
}
