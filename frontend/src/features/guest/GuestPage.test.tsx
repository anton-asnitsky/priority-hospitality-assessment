import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { Booking, BookingPage } from '../../api/generated/model/index.ts';
import { addDays, hotelToday } from '../../shared/lib/hotelTime.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { GUEST1_ID, server } from '../../test/server.ts';

const today = hotelToday();

function booking(n: number, checkIn: string, nights: number, status: Booking['status'] = 'Confirmed'): Booking {
  return {
    id: `0194a2d7-3b1e-7f4c-a5d6-${String(n).padStart(12, '0')}`,
    guestId: GUEST1_ID,
    hotelId: 1,
    roomId: n,
    roomNumber: String(100 + n),
    roomType: 'Standard',
    checkIn,
    checkOut: addDays(checkIn, nights),
    nights,
    status,
    totalAmount: nights * 100,
    currency: 'USD',
    createdAt: '2026-11-01T09:00:00Z',
    updatedAt: '2026-11-01T09:00:00Z',
  };
}

// API order: check-in descending.
const history = [
  booking(1, addDays(today, 30), 2),
  booking(2, addDays(today, 5), 3),
  booking(3, addDays(today, 3), 1, 'Cancelled'),
  booking(4, addDays(today, -20), 2),
];

function serveHistory(items: Booking[], totalCount = items.length) {
  const pages: string[] = [];
  server.use(
    http.get(`*/api/guests/${GUEST1_ID}/bookings`, ({ request }) => {
      const url = new URL(request.url);
      const page = Number(url.searchParams.get('page'));
      pages.push(url.search);
      const body: BookingPage = { items: page === 1 ? items : [], page, pageSize: 100, totalCount };
      if (page === 2) body.items = [booking(9, addDays(today, -400), 1)];
      return HttpResponse.json(body);
    }),
  );
  return pages;
}

async function openAs(username: string, path = `/guest/${GUEST1_ID}`) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`);
  await signIn(view.user, username);
  return view;
}

describe('/guest/:id', () => {
  it('greets the guest and groups the history into tabs, soonest upcoming stay first', async () => {
    serveHistory(history);
    const { user } = await openAs('guest1');

    expect(await screen.findByRole('heading', { level: 1, name: 'Hello, guest1' })).toBeInTheDocument();
    expect(await screen.findByRole('tab', { name: 'Upcoming (2)' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: 'Past (1)' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Cancelled (1)' })).toBeInTheDocument();

    const upcoming = within(screen.getByRole('tabpanel')).getAllByRole('link');
    expect(upcoming.map((link) => link.getAttribute('href'))).toEqual([
      `/booking/${history[1]?.id ?? ''}`,
      `/booking/${history[0]?.id ?? ''}`,
    ]);
    expect(within(screen.getByRole('tabpanel')).getByText('$300.00')).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: 'Cancelled (1)' }));
    const panel = await screen.findByRole('tabpanel', { name: 'Cancelled (1)' });
    expect(within(panel).getByText('Room 103 · Standard')).toBeInTheDocument();
    expect(within(panel).getByText('Cancelled')).toBeInTheDocument();
  });

  it('opens a booking from the list', async () => {
    serveHistory(history);
    const { user, router } = await openAs('guest1');

    await user.click(await screen.findByRole('link', { name: /^Room 102 · / }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/booking/${history[1]?.id ?? ''}`);
    });
  });

  it('shows an empty state with a link to search', async () => {
    serveHistory([]);
    const { user, router } = await openAs('guest1');

    expect(await screen.findByText('No bookings yet')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Find a room' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/search');
    });
  });

  it('loads more pages on demand', async () => {
    const pages = serveHistory(history, 101);
    const { user } = await openAs('guest1');

    expect(await screen.findByText('Showing 4 of 101 bookings.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show more bookings' }));

    expect(await screen.findByRole('tab', { name: 'Past (2)' })).toBeInTheDocument();
    expect(pages).toEqual(['?page=1&pageSize=100', '?page=2&pageSize=100']);
  });

  it('lets staff open any guest', async () => {
    serveHistory(history);
    await openAs('staff');

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest bookings' })).toBeInTheDocument();
    expect(screen.getByText(`Bookings of guest ${GUEST1_ID}.`)).toBeInTheDocument();
  });

  it.each([
    [403, 'forbidden', 'Not your bookings'],
    [404, 'guest_not_found', 'Guest not found'],
  ])('shows its own page for %s', async (status, code, title) => {
    server.use(
      http.get(`*/api/guests/${GUEST1_ID}/bookings`, () =>
        HttpResponse.json({ status, code }, { status, headers: { 'Content-Type': 'application/problem+json' } }),
      ),
    );
    await openAs('guest1');

    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeInTheDocument();
  });

  it('treats an id that is not a guest id as not found', async () => {
    await openAs('guest1', '/guest/abc');

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest not found' })).toBeInTheDocument();
  });

  it('offers Retry when the history cannot be loaded', async () => {
    let calls = 0;
    server.use(
      http.get(`*/api/guests/${GUEST1_ID}/bookings`, () => {
        calls += 1;
        return calls === 1
          ? HttpResponse.json({ status: 500, code: 'internal_error' }, { status: 500 })
          : HttpResponse.json({ items: history, page: 1, pageSize: 100, totalCount: 4 });
      }),
    );
    const { user } = await openAs('guest1');

    expect(await screen.findByText(/We could not load the bookings/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('tab', { name: 'Upcoming (2)' })).toBeInTheDocument();
  });

  it('names the hotel of each booking, with "Hotel {id}" for one the list lacks', async () => {
    serveHistory([
      { ...booking(1, addDays(today, 30), 2), hotelId: 2 },
      { ...booking(2, addDays(today, 5), 3), hotelId: 9 },
    ]);
    await openAs('guest1');

    expect(await screen.findByText('Red Sea Resort', { selector: 'bdi' })).toBeInTheDocument();
    expect(screen.getByText('Hotel 9', { selector: 'bdi' })).toBeInTheDocument();
  });
});
