import { createContext, useContext } from 'react';
import type { TokenResponse } from '../../api/generated/model/index.ts';

export type Role = TokenResponse['role'];

/** What the UI knows about the signed-in user; the API stays the authority (403 is handled per page). */
export interface Session {
  readonly username: string;
  readonly role: Role;
  /** The user's guest id for Guest users, null for Staff/Admin. */
  readonly guestId: string | null;
  readonly expiresAt: number;
}

export interface AuthContextValue {
  readonly session: Session | null;
  /**
   * Why there is no session: `signedOut` after the user signed out (protected pages go to search),
   * `expired` when the API rejected the token or it ran out (protected pages go to login with a notice),
   * `erased` after the guest erased their data (F-62: like `signedOut`, plus a notice in the layout).
   */
  readonly endReason: 'none' | 'signedOut' | 'expired' | 'erased';
  readonly signIn: (username: string, token: TokenResponse) => void;
  readonly signOut: (reason?: 'erased') => void;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) throw new Error('useAuth must be used inside <AuthProvider>.');
  return value;
}

/**
 * Only same-origin paths are valid `returnTo` targets, so the login page cannot be turned into an open redirect
 * (`//evil.example`, `/\evil.example`, control characters and absolute URLs fall back to the search page).
 */
export function safeReturnTo(value: string | null | undefined, fallback = '/search'): string {
  if (!value?.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) return fallback;
  // Browsers drop tabs and newlines in URLs, so `/\t/evil.example` would become `//evil.example`.
  // eslint-disable-next-line no-control-regex -- matching control characters is the point.
  if (/[\u0000-\u001f\u007f]/.test(value)) return fallback;
  const target = new URL(value, window.location.origin);
  if (target.origin !== window.location.origin || target.pathname.startsWith('/login')) return fallback;
  return `${target.pathname}${target.search}${target.hash}`;
}
