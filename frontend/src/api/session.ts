/**
 * The access token lives in memory only (ADR 0014, frontend.md section 5): never in localStorage or a cookie,
 * so script injection cannot read it from storage and a page reload signs the user out (accepted, RR-05).
 * The AuthProvider owns the session; this module only lets the fetch mutator read the token and report a 401.
 */
let accessToken: string | null = null;
let unauthorizedListener: (() => void) | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
}

/** Called once by the AuthProvider; the mutator calls it when the API rejects the token. */
export function onUnauthorized(listener: (() => void) | null): void {
  unauthorizedListener = listener;
}

export function notifyUnauthorized(): void {
  unauthorizedListener?.();
}
