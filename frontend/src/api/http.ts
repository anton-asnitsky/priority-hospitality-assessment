import { ApiError, toProblem } from './problem.ts';
import { getAccessToken, notifyUnauthorized } from './session.ts';

/** Orval types every hook's error as this (frontend.md section 3): the mutator throws nothing else. */
// eslint-disable-next-line @typescript-eslint/no-unused-vars -- Orval passes the documented error bodies here.
export type ErrorType<_Body> = ApiError;

/** Relative `/api` by default: same origin through nginx / the gateway, so no CORS (ADR 0009, 0010). */
const baseUrl: string = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '';

export const REQUEST_TIMEOUT_MS = 15_000;

/**
 * The custom fetch mutator of the generated client, and the only code that talks to the network.
 * Adds the bearer token and an `X-Correlation-ID`, applies a timeout, and turns every failure into an
 * {@link ApiError} with the parsed Problem Details. A 401 on an authenticated call ends the session.
 */
export async function apiFetch<T>(url: string, init: RequestInit = {}): Promise<T> {
  const correlationId = crypto.randomUUID();
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json, application/problem+json');
  headers.set('X-Correlation-ID', correlationId);
  const token = getAccessToken();
  if (token) headers.set('Authorization', `Bearer ${token}`);

  const timeout = AbortSignal.timeout(REQUEST_TIMEOUT_MS);
  const signal = init.signal ? AbortSignal.any([init.signal, timeout]) : timeout;

  let response: Response;
  try {
    response = await fetch(new URL(`${baseUrl}${url}`, window.location.origin), { ...init, headers, signal });
  } catch (error) {
    // A caller's own abort (TanStack Query cancelling a stale request) is not an error to report.
    if (init.signal?.aborted) throw error;
    throw new ApiError(timeout.aborted ? 'timeout' : 'network', 0, correlationId);
  }

  if (!response.ok) {
    const body: unknown = await response.json().catch(() => undefined);
    // Only when the rejected token is still the current one: a late 401 for a previous user's request must not
    // end the session of whoever signed in since.
    if (response.status === 401 && token && getAccessToken() === token) notifyUnauthorized();
    throw new ApiError(
      'http',
      response.status,
      correlationId,
      toProblem(response.status, body),
      retryAfterSeconds(response.headers.get('Retry-After')),
    );
  }

  if (response.status === 204 || response.headers.get('Content-Length') === '0') {
    return undefined as T;
  }

  return (await response.json()) as T;
}

/** `Retry-After` in its delta-seconds form (what the API sends); an HTTP date or junk is ignored. */
function retryAfterSeconds(value: string | null): number | undefined {
  if (!value || !/^\d{1,6}$/.test(value.trim())) return undefined;
  return Number(value.trim());
}
