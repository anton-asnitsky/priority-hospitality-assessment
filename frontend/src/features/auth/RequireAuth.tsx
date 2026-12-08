import { Spin } from 'antd';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useLocation } from 'react-router';
import { useOffline } from '../../pwa/context.ts';
import { useAuth, type Role } from './session.ts';

/**
 * Sends visitors without a session to `/login?returnTo=<this page>` (or to search right after they signed out);
 * with `roles`, other roles go to search. UI convenience only: the API checks every request (ADR 0014).
 *
 * F-67: offline, the owner of the bookings saved on this device sees them read-only without a session (the token is
 * in memory only, so a reload while offline cannot keep one); back online, sign-in is required again.
 */
export function RequireAuth({ children, roles }: { readonly children: ReactNode; readonly roles?: readonly Role[] }) {
  const { session, endReason } = useAuth();
  const { online, ready, offlineOwner } = useOffline();
  const location = useLocation();
  const { t } = useTranslation();
  // Signing out on a protected page leaves it for search instead of asking to sign in again.
  if (!session && (endReason === 'signedOut' || endReason === 'erased')) return <Navigate to="/search" replace />;
  if (!session) {
    if (offlineOwner && (!roles || roles.includes('Guest'))) return children;
    // Offline, the saved bookings are still being read: wait instead of sending the visitor to a sign-in that
    // cannot work.
    if (!online && !ready) return <Spin aria-label={t('loading')} />;
    const returnTo = `${location.pathname}${location.search}`;
    return <Navigate to={`/login?returnTo=${encodeURIComponent(returnTo)}`} replace />;
  }

  if (roles && !roles.includes(session.role)) {
    return <Navigate to="/search" replace />;
  }

  return children;
}
