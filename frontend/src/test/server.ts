import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

export const GUEST1_ID = '0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3';

/** Demo users as the Booking API knows them (F-11); the password is `<user>-demo`. */
export const handlers = [
  http.post('*/api/auth/token', async ({ request }) => {
    const body = (await request.json()) as { username: string; password: string };
    if (body.password !== `${body.username}-demo`) {
      return HttpResponse.json(
        { status: 401, title: 'Invalid credentials', code: 'invalid_credentials', traceId: '00-abc-01' },
        { status: 401, headers: { 'Content-Type': 'application/problem+json' } },
      );
    }

    const isGuest = body.username.startsWith('guest');
    return HttpResponse.json({
      accessToken: `token-${body.username}`,
      tokenType: 'Bearer',
      expiresIn: 1800,
      role: isGuest ? 'Guest' : body.username === 'admin' ? 'Admin' : 'Staff',
      guestId: isGuest ? GUEST1_ID : null,
    });
  }),
];

export const server = setupServer(...handlers);
