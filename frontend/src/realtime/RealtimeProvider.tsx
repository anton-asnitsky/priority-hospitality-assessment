import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { getAccessToken } from '../api/session.ts';
import { queryKeys } from '../api/queryKeys.ts';
import { useAuth } from '../features/auth/session.ts';
import { connectBookingsHub, type BookingStatusChanged, type LiveState } from './connection.ts';
import { RealtimeContext, type RealtimeContextValue } from './context.ts';

/** Every guest-history query (`['guest', id, 'bookings', ...]`); a push does not name the guest. */
const GUEST_FAMILY = ['guest'] as const;
const BOOKING_FAMILY = ['booking'] as const;

/**
 * F-66 (frontend.md section 6): one hub connection per signed-in session, stopped on sign-out or expiry. A push
 * invalidates the booking and the guest histories, so the open page re-reads them through the API; after a gap every
 * booking query is re-read, so missed pushes heal themselves.
 */
export function RealtimeProvider({ children }: { readonly children: ReactNode }) {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const [state, setState] = useState<LiveState | null>(null);
  const listeners = useRef(new Set<(change: BookingStatusChanged) => void>());
  const signedIn = session !== null;

  useEffect(() => {
    if (!signedIn) return undefined;

    let cancelled = false;
    let stop: (() => Promise<void>) | undefined;
    void connectBookingsHub(
      {
        onChange: (change) => {
          if (cancelled) return;
          void queryClient.invalidateQueries({ queryKey: queryKeys.booking(change.bookingId) });
          void queryClient.invalidateQueries({ queryKey: GUEST_FAMILY });
          for (const listener of listeners.current) listener(change);
        },
        onState: (next) => {
          if (!cancelled) setState(next);
        },
        onResync: () => {
          if (cancelled) return;
          void queryClient.invalidateQueries({ queryKey: BOOKING_FAMILY });
          void queryClient.invalidateQueries({ queryKey: GUEST_FAMILY });
        },
      },
      getAccessToken,
    ).then(
      (connection) => {
        if (cancelled) void connection.stop();
        else stop = connection.stop;
      },
      () => {
        // The client library failed to load (e.g. offline): pages still work, just not live.
        if (!cancelled) setState('disconnected');
      },
    );

    return () => {
      cancelled = true;
      setState(null);
      void stop?.();
    };
  }, [signedIn, queryClient]);

  const subscribe = useCallback((listener: (change: BookingStatusChanged) => void) => {
    listeners.current.add(listener);
    return () => {
      listeners.current.delete(listener);
    };
  }, []);

  // Signed in but not yet reported: the connection is being set up.
  const shown = signedIn ? (state ?? 'connecting') : null;
  const value = useMemo<RealtimeContextValue>(() => ({ state: shown, subscribe }), [shown, subscribe]);
  return <RealtimeContext value={value}>{children}</RealtimeContext>;
}
