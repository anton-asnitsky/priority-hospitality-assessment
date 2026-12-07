import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { server } from '../test/server.ts';
import { apiFetch } from './http.ts';
import { ApiError, fieldErrorCodes } from './problem.ts';
import { onUnauthorized, setAccessToken } from './session.ts';

describe('apiFetch', () => {
  afterEach(() => {
    onUnauthorized(null);
  });

  it('sends the bearer token and a correlation id, and returns the JSON body', async () => {
    let seen: Headers | undefined;
    server.use(
      http.get('*/api/ping', ({ request }) => {
        seen = request.headers;
        return HttpResponse.json({ ok: true });
      }),
    );
    setAccessToken('abc');

    await expect(apiFetch('/api/ping', { method: 'GET' })).resolves.toEqual({ ok: true });

    expect(seen?.get('Authorization')).toBe('Bearer abc');
    expect(seen?.get('X-Correlation-ID')).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('sends no Authorization header when signed out', async () => {
    let auth: string | null = 'unset';
    server.use(
      http.get('*/api/ping', ({ request }) => {
        auth = request.headers.get('Authorization');
        return HttpResponse.json({});
      }),
    );

    await apiFetch('/api/ping', { method: 'GET' });

    expect(auth).toBeNull();
  });

  it('returns undefined for 204', async () => {
    server.use(http.delete('*/api/bookings/1', () => new HttpResponse(null, { status: 204 })));

    await expect(apiFetch('/api/bookings/1', { method: 'DELETE' })).resolves.toBeUndefined();
  });

  it('turns Problem Details into an ApiError with code and field codes', async () => {
    server.use(
      http.post('*/api/bookings', () =>
        HttpResponse.json(
          {
            status: 400,
            title: 'One or more validation errors occurred.',
            code: 'validation_failed',
            traceId: '00-1-01',
            errors: { checkIn: ['Check-in cannot be in the past.'] },
            errorCodes: { checkIn: ['checkin_in_past'] },
          },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );

    const error = await apiFetch('/api/bookings', { method: 'POST' }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    const apiError = error as ApiError;
    expect(apiError.status).toBe(400);
    expect(apiError.code).toBe('validation_failed');
    expect(apiError.isTransient).toBe(false);
    expect(apiError.problem?.traceId).toBe('00-1-01');
    expect(fieldErrorCodes(apiError)).toEqual({ checkIn: 'checkin_in_past' });
  });

  it.each([
    ['30', 30],
    ['Wed, 21 Oct 2026 07:28:00 GMT', undefined],
    [null, undefined],
  ])('reads Retry-After %s on a 429 as %s seconds', async (header, expected) => {
    server.use(
      http.get('*/api/rooms/availability', () =>
        HttpResponse.json(
          { status: 429, code: 'rate_limited' },
          { status: 429, headers: header ? { 'Retry-After': header } : {} },
        ),
      ),
    );

    const error = (await apiFetch('/api/rooms/availability').catch((e: unknown) => e)) as ApiError;

    expect(error.code).toBe('rate_limited');
    expect(error.retryAfterSeconds).toBe(expected);
  });

  it('marks 5xx and network failures as transient', async () => {
    server.use(
      http.get('*/api/down', () => new HttpResponse('oops', { status: 503 })),
      http.get('*/api/gone', () => HttpResponse.error()),
    );

    const unavailable = (await apiFetch('/api/down', { method: 'GET' }).catch((e: unknown) => e)) as ApiError;
    const network = (await apiFetch('/api/gone', { method: 'GET' }).catch((e: unknown) => e)) as ApiError;

    expect(unavailable.isTransient).toBe(true);
    expect(unavailable.code).toBe('unknown_error');
    expect(network.kind).toBe('network');
    expect(network.status).toBe(0);
    expect(network.code).toBe('network_error');
    expect(network.isTransient).toBe(true);
  });

  it('ends the session on 401 only when a token was sent', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json({ code: 'unauthorized' }, { status: 401 })));
    const listener = vi.fn();
    onUnauthorized(listener);

    await apiFetch('/api/me', { method: 'GET' }).catch(() => undefined);
    expect(listener).not.toHaveBeenCalled();

    setAccessToken('expired');
    await apiFetch('/api/me', { method: 'GET' }).catch(() => undefined);
    expect(listener).toHaveBeenCalledOnce();
  });

  it("does not end a newer user's session when an older request comes back 401", async () => {
    let answer: (() => void) | undefined;
    server.use(
      http.get(
        '*/api/me',
        () =>
          new Promise<Response>((resolve) => {
            answer = () => {
              resolve(HttpResponse.json({ code: 'unauthorized' }, { status: 401 }));
            };
          }),
      ),
    );
    const listener = vi.fn();
    onUnauthorized(listener);
    setAccessToken('first-user');

    const pending = apiFetch('/api/me', { method: 'GET' }).catch(() => undefined);
    await vi.waitFor(() => {
      expect(answer).toBeDefined();
    });
    setAccessToken('second-user');
    answer?.();
    await pending;

    expect(listener).not.toHaveBeenCalled();
  });

  it("rethrows the caller's own abort instead of reporting a network error", async () => {
    server.use(http.get('*/api/slow', () => new Promise(() => undefined)));
    const controller = new AbortController();

    const pending = apiFetch('/api/slow', { method: 'GET', signal: controller.signal });
    controller.abort();

    await expect(pending).rejects.not.toBeInstanceOf(ApiError);
  });
});
