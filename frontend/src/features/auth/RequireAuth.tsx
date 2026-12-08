import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router';
import { useAuth, type Role } from './session.ts';

/**
 * Sends visitors without a session to `/login?returnTo=<this page>` (or to search right after they signed out);
 * with `roles`, other roles go to search. UI convenience only: the API checks every request (ADR 0014).
 */
export function RequireAuth({ children, roles }: { readonly children: ReactNode; readonly roles?: readonly Role[] }) {
  const { session, endReason } = useAuth();
  const location = useLocation();
  // Signing out on a protected page leaves it for search instead of asking to sign in again.
  if (!session && (endReason === 'signedOut' || endReason === 'erased')) return <Navigate to="/search" replace />;
  if (!session) {
    const returnTo = `${location.pathname}${location.search}`;
    return <Navigate to={`/login?returnTo=${encodeURIComponent(returnTo)}`} replace />;
  }

  if (roles && !roles.includes(session.role)) {
    return <Navigate to="/search" replace />;
  }

  return children;
}
