import { createContext, useContext } from 'react';
import { useAuth, type Role } from '../features/auth/session.ts';
import type { OfflineOwner } from './offlineStore.ts';

export interface OfflineContextValue {
  /** Whether the browser has a connection. */
  readonly online: boolean;
  /** False until the saved bookings have been read at start-up. */
  readonly ready: boolean;
  /**
   * Set only while the browser is offline and nobody is signed in (a reload ended the in-memory session, RR-05):
   * whose saved bookings the device shows, read-only (frontend.md section 7, RR-27).
   */
  readonly offlineOwner: OfflineOwner | null;
  /** Deletes the bookings saved on this device. */
  readonly forget: () => Promise<void>;
}

export const OfflineContext = createContext<OfflineContextValue | null>(null);

export function useOffline(): OfflineContextValue {
  const value = useContext(OfflineContext);
  if (!value) throw new Error('useOffline must be used inside <OfflineProvider>.');
  return value;
}

export interface Viewer {
  readonly username: string;
  readonly role: Role;
  readonly guestId: string | null;
  /** True for the read-only offline view of saved bookings, without a session. */
  readonly offline: boolean;
}

/** Who the pages are shown to: the signed-in user, or the owner of the saved bookings in the offline view. */
export function useViewer(): Viewer | null {
  const { session } = useAuth();
  const { offlineOwner } = useOffline();
  if (session) return { username: session.username, role: session.role, guestId: session.guestId, offline: false };
  if (offlineOwner)
    return { username: offlineOwner.username, role: 'Guest', guestId: offlineOwner.guestId, offline: true };
  return null;
}
