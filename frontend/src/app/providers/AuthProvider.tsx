import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { TokenResponse } from '../../api/generated/model/index.ts';
import { onUnauthorized, setAccessToken } from '../../api/session.ts';
import { AuthContext, type AuthContextValue, type Session } from '../../features/auth/session.ts';

/**
 * Holds the session in React state and the token in the API module's memory (ADR 0014: never persisted).
 * Signing out, a 401 from the API and token expiry all clear the token and the query cache, so no data of
 * the previous user stays on screen.
 */
export function AuthProvider({ children }: { readonly children: ReactNode }) {
  const queryClient = useQueryClient();
  const [session, setSession] = useState<Session | null>(null);
  const [endReason, setEndReason] = useState<AuthContextValue['endReason']>('none');

  const end = useCallback(
    (reason: 'signedOut' | 'expired' | 'erased') => {
      setAccessToken(null);
      setSession(null);
      setEndReason(reason);
      queryClient.clear();
    },
    [queryClient],
  );

  const signIn = useCallback((username: string, token: TokenResponse) => {
    setAccessToken(token.accessToken);
    setEndReason('none');
    setSession({
      username,
      role: token.role,
      guestId: token.guestId ?? null,
      expiresAt: Date.now() + token.expiresIn * 1000,
    });
  }, []);

  const signOut = useCallback(
    (reason?: 'erased') => {
      end(reason ?? 'signedOut');
    },
    [end],
  );

  useEffect(() => {
    onUnauthorized(() => {
      end('expired');
    });
    return () => {
      onUnauthorized(null);
    };
  }, [end]);

  useEffect(() => {
    if (!session) return undefined;
    const timer = window.setTimeout(
      () => {
        end('expired');
      },
      Math.max(0, session.expiresAt - Date.now()),
    );
    return () => {
      window.clearTimeout(timer);
    };
  }, [session, end]);

  const value = useMemo<AuthContextValue>(
    () => ({ session, endReason, signIn, signOut }),
    [session, endReason, signIn, signOut],
  );
  return <AuthContext value={value}>{children}</AuthContext>;
}
