import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

export const GUEST1_ID = '0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3';

/** A guest1 booking for 10 to 13 Jan 2099, served for any booking id unless a test overrides it. */
export function demoBooking(id: string) {
  return {
    id,
    guestId: GUEST1_ID,
    hotelId: 1,
    roomId: 6,
    roomNumber: '204',
    roomType: 'Deluxe',
    checkIn: '2099-01-10',
    checkOut: '2099-01-13',
    nights: 3,
    status: 'Confirmed',
    totalAmount: 300,
    currency: 'USD',
    createdAt: '2026-12-01T09:15:22Z',
    updatedAt: '2026-12-01T09:15:22Z',
  };
}

/** F-70: what a guest who saved nothing gets. */
export function emptyPreferences(guestId: string) {
  return {
    guestId,
    roomType: null,
    floor: null,
    bedType: null,
    dietaryRestrictions: [],
    dietaryConsentAt: null,
    updatedAt: null,
  };
}

/** Demo users as the Booking API knows them (F-11); the password is `<user>-demo`. */
export const HOTELS = [
  { id: 1, name: 'Grand Hotel', city: 'Tel Aviv', timeZone: 'Asia/Jerusalem' },
  { id: 2, name: 'Red Sea Resort', city: 'Eilat', timeZone: 'Asia/Jerusalem' },
];

export const handlers = [
  http.get('*/api/hotels', () => HttpResponse.json({ hotels: HOTELS })),
  http.get('*/api/guests/:id/preferences', ({ params, request }) =>
    request.headers.get('Authorization')?.startsWith('Bearer ')
      ? HttpResponse.json(emptyPreferences(String(params.id)))
      : HttpResponse.json({ status: 401, code: 'unauthorized' }, { status: 401 }),
  ),
  http.get('*/api/guests/:id/bookings', ({ request }) =>
    request.headers.get('Authorization')?.startsWith('Bearer ')
      ? HttpResponse.json({ items: [], page: 1, pageSize: 100, totalCount: 0 })
      : HttpResponse.json({ status: 401, code: 'unauthorized' }, { status: 401 }),
  ),
  // Like the API: no bearer token, no booking.
  http.get('*/api/bookings/:id', ({ params, request }) =>
    request.headers.get('Authorization')?.startsWith('Bearer ')
      ? HttpResponse.json(demoBooking(String(params.id)))
      : HttpResponse.json({ status: 401, code: 'unauthorized' }, { status: 401 }),
  ),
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
