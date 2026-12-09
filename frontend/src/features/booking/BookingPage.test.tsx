import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { Booking } from '../../api/generated/model/index.ts';
import { addDays, hotelToday } from '../../shared/lib/hotelTime.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { GUEST1_ID, server } from '../../test/server.ts';

const today = hotelToday();
const ID = '0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d';

function booking(overrides: Partial<Booking> = {}): Booking {
  return {
    id: ID,
    guestId: GUEST1_ID,
    hotelId: 1,
    roomId: 6,
    roomNumber: '204',
    roomType: 'Deluxe',
    checkIn: addDays(today, 10),
    checkOut: addDays(today, 13),
    nights: 3,
    status: 'Confirmed',
    totalAmount: 300,
    currency: 'USD',
    createdAt: '2026-12-01T09:15:22Z',
    updatedAt: '2026-12-01T09:15:22Z',
    ...overrides,
  };
}

function problem(status: number, code: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { status, code, traceId: '00-abc-01', ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

/** Serves one booking that PUT and DELETE change, like the API does; records the requests. */
function serveBooking(initial: Booking = booking()) {
  let current = initial;
  const requests: { method: string; body?: unknown }[] = [];
  server.use(
    http.get(`*/api/bookings/${ID}`, () => HttpResponse.json(current)),
    http.put(`*/api/bookings/${ID}`, async ({ request }) => {
      const body = (await request.json()) as { checkIn: string; checkOut: string };
      requests.push({ method: 'PUT', body });
      current = { ...current, ...body, nights: 4, totalAmount: 400, updatedAt: '2026-12-07T10:00:00Z' };
      return HttpResponse.json(current);
    }),
    http.delete(`*/api/bookings/${ID}`, () => {
      requests.push({ method: 'DELETE' });
      current = { ...current, status: 'Cancelled' };
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return requests;
}

async function openAsGuest(path = `/booking/${ID}`) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`);
  await signIn(view.user, 'guest1');
  return view;
}

describe('/booking/:id', () => {
  it('shows the booking with its status, stay and total', async () => {
    serveBooking();
    await openAsGuest();

    expect(await screen.findByRole('heading', { level: 1, name: 'Booking for room 204' })).toBeInTheDocument();
    expect(screen.getByText('Confirmed')).toBeInTheDocument();
    expect(screen.getByText('204 · Deluxe')).toBeInTheDocument();
    expect(screen.getByText(/3 nights/)).toBeInTheDocument();
    expect(screen.getByText('$300.00')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Back to my bookings' })).toHaveAttribute('href', `/guest/${GUEST1_ID}`);
    expect(screen.getByRole('form', { name: 'Edit dates' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cancel booking' })).toBeInTheDocument();
  });

  it('changes the dates and shows the new total', async () => {
    const requests = serveBooking();
    const { user } = await openAsGuest();

    const save = await screen.findByRole('button', { name: 'Save changes' });
    expect(save).toBeDisabled();

    const checkOut = screen.getByLabelText('Check-out');
    await user.clear(checkOut);
    await user.type(checkOut, addDays(today, 14));
    await user.tab();
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByText('Booking updated.')).toBeInTheDocument();
    expect(requests).toEqual([
      { method: 'PUT', body: { roomId: 6, checkIn: addDays(today, 10), checkOut: addDays(today, 14) } },
    ]);
    expect(screen.getByText('$400.00')).toBeInTheDocument();
  });

  it('validates the new dates inline', async () => {
    serveBooking();
    const { user } = await openAsGuest();

    const checkOut = await screen.findByLabelText('Check-out');
    await user.clear(checkOut);
    await user.type(checkOut, addDays(today, 9));
    await user.tab();

    expect(await screen.findByText('Check-out must be after check-in.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeDisabled();
  });

  it('explains a conflict when the room is taken for the new dates', async () => {
    serveBooking();
    server.use(http.put(`*/api/bookings/${ID}`, () => problem(409, 'room_unavailable')));
    const { user } = await openAsGuest();

    const checkOut = await screen.findByLabelText('Check-out');
    await user.clear(checkOut);
    await user.type(checkOut, addDays(today, 14));
    await user.tab();
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByText('This room is no longer available for these dates.')).toBeInTheDocument();
  });

  it('cancels after confirmation and becomes read-only', async () => {
    const requests = serveBooking();
    const { user } = await openAsGuest();

    await user.click(await screen.findByRole('button', { name: 'Cancel booking' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('Cancel this booking?')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Keep booking' }));
    expect(requests).toEqual([]);

    await user.click(screen.getByRole('button', { name: 'Cancel booking' }));
    await user.click(await screen.findByRole('button', { name: 'Yes, cancel booking' }));

    expect(await screen.findByText('Booking cancelled.')).toBeInTheDocument();
    expect(requests).toEqual([{ method: 'DELETE' }]);
    expect(await screen.findByText('This booking is cancelled and can no longer be changed.')).toBeInTheDocument();
    expect(screen.getByText('Cancelled')).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Edit dates' })).not.toBeInTheDocument();
  });

  it('is read-only from the check-in day', async () => {
    serveBooking(booking({ checkIn: today, checkOut: addDays(today, 2) }));
    await openAsGuest();

    expect(
      await screen.findByText(
        'Changes and cancellation close the day before check-in, so this booking is now read-only.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel booking' })).not.toBeInTheDocument();
  });

  it.each([
    [404, 'booking_not_found', 'Booking not found'],
    [403, 'forbidden', 'Not your booking'],
  ])('shows its own page for %s', async (status, code, title) => {
    server.use(http.get(`*/api/bookings/${ID}`, () => problem(status, code)));
    await openAsGuest();

    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Search for a room' })).toBeInTheDocument();
  });

  it('treats an id that is not a booking id as not found without asking the API', async () => {
    let calls = 0;
    server.use(
      http.get('*/api/bookings/*', () => {
        calls += 1;
        return HttpResponse.json({});
      }),
    );
    await openAsGuest('/booking/not-an-id');

    expect(await screen.findByRole('heading', { level: 1, name: 'Booking not found' })).toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it('offers Retry when the booking cannot be loaded', async () => {
    let calls = 0;
    server.use(
      http.get(`*/api/bookings/${ID}`, () => {
        calls += 1;
        return calls === 1 ? problem(500, 'internal_error') : HttpResponse.json(booking());
      }),
    );
    const { user } = await openAsGuest();

    expect(await screen.findByText(/We could not load this booking/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Retry' }));

    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 1, name: 'Booking for room 204' })).toBeInTheDocument();
    });
  });

  it('shows the name of the booking’s hotel, or "Hotel {id}" when the list does not know it', async () => {
    serveBooking(booking({ hotelId: 2 }));
    await openAsGuest();
    expect(await screen.findByText('Red Sea Resort')).toBeInTheDocument();
  });

  it('lists the hotel first in the details', async () => {
    serveBooking(booking({ hotelId: 2 }));
    await openAsGuest();
    const first = (await screen.findByText('Red Sea Resort')).closest('dl')?.querySelector('dt');
    expect(first).toHaveTextContent('Hotel');
  });

  it('falls back to "Hotel {id}" when the hotels request fails', async () => {
    server.use(http.get('*/api/hotels', () => problem(500, 'server_error')));
    serveBooking(booking({ hotelId: 7 }));
    await openAsGuest();
    expect(await screen.findByText('Hotel 7')).toBeInTheDocument();
  });
});
