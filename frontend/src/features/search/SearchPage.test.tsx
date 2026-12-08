import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { AvailabilityResponse, Booking } from '../../api/generated/model/index.ts';
import { addDays, hotelToday } from '../../shared/lib/hotelTime.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { GUEST1_ID, server } from '../../test/server.ts';

const today = hotelToday();
const checkIn = addDays(today, 10);
const checkOut = addDays(today, 13);
const searchPath = `/search?checkin=${checkIn}&checkout=${checkOut}`;
const BOOKING_ID = '0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d';

function availability(rooms: AvailabilityResponse['rooms'], from = checkIn, to = checkOut): AvailabilityResponse {
  return { checkIn: from, checkOut: to, nights: 3, currency: 'USD', rooms };
}

const twoRooms = [
  { roomId: 6, roomNumber: '204', roomType: 'Deluxe', nightlyRate: 100, totalPrice: 300 },
  { roomId: 1, roomNumber: '101', roomType: 'Standard', nightlyRate: 100, totalPrice: 300 },
] as const satisfies AvailabilityResponse['rooms'];

/** Answers availability with `rooms` and records every search's query string. */
function serveAvailability(rooms: AvailabilityResponse['rooms'] = [...twoRooms]) {
  const searches: string[] = [];
  server.use(
    http.get('*/api/rooms/availability', ({ request }) => {
      const url = new URL(request.url);
      searches.push(url.search);
      return HttpResponse.json(
        availability(rooms, url.searchParams.get('checkin') ?? '', url.searchParams.get('checkout') ?? ''),
      );
    }),
  );
  return searches;
}

function problem(status: number, body: Record<string, unknown>, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { status, traceId: '00-abc-01', ...body },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  );
}

describe('/search', () => {
  it('searches from the form, keeps the stay in the URL and shows room cards', async () => {
    const searches = serveAvailability();
    const { router, user } = renderApp('/search');

    const checkInInput = await screen.findByLabelText('Check-in');
    expect(checkInInput).toHaveValue(today);
    expect(screen.getByLabelText('Check-out')).toHaveValue(addDays(today, 1));

    await user.clear(checkInInput);
    await user.type(checkInInput, checkIn);
    await user.clear(screen.getByLabelText('Check-out'));
    await user.type(screen.getByLabelText('Check-out'), checkOut);
    await user.click(screen.getByRole('button', { name: 'Search availability' }));

    expect(await screen.findByText('2 rooms available at Grand Hotel for 3 nights')).toBeInTheDocument();
    expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}`);
    expect(searches).toEqual([`?checkin=${checkIn}&checkout=${checkOut}`]);

    const [card, ...others] = screen.getAllByRole('listitem');
    expect(others).toHaveLength(1);
    if (!card) throw new Error('No room card.');
    const first = within(card);
    expect(first.getByRole('heading', { name: 'Room 204' })).toBeInTheDocument();
    expect(first.getByText('Deluxe')).toBeInTheDocument();
    expect(first.getByText('$300.00 for 3 nights')).toBeInTheDocument();
    expect(first.getByText('$100.00 per night')).toBeInTheDocument();
    expect(first.getByRole('button', { name: 'Sign in to book room 204' })).toBeInTheDocument();
  });

  it('shows the empty state when no room is free', async () => {
    serveAvailability([]);
    renderApp(searchPath);

    expect(await screen.findByText('No rooms available for these dates')).toBeInTheDocument();
    expect(screen.getByText('Try other dates.')).toBeInTheDocument();
  });

  it('validates the dates inline and disables search while they are invalid', async () => {
    const searches = serveAvailability();
    const { user } = renderApp('/search');

    const checkOutInput = await screen.findByLabelText('Check-out');
    await user.clear(checkOutInput);
    await user.type(checkOutInput, today);
    await user.tab();

    expect(await screen.findByText('Check-out must be after check-in.')).toBeInTheDocument();
    expect(checkOutInput).toHaveAttribute('aria-invalid', 'true');
    expect(checkOutInput).toHaveAccessibleDescription('Check-out must be after check-in.');
    expect(screen.getByRole('button', { name: 'Search availability' })).toBeDisabled();

    await user.clear(checkOutInput);
    await user.type(checkOutInput, addDays(today, 31));
    await user.tab();
    expect(await screen.findByText('Stays are limited to 30 nights.')).toBeInTheDocument();
    expect(searches).toEqual([]);
  });

  it('explains a stale shared link instead of searching', async () => {
    const searches = serveAvailability();
    renderApp(`/search?checkin=${addDays(today, -2)}&checkout=${addDays(today, 1)}`);

    expect(await screen.findByText('Choose a check-in date from today onwards.')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Available rooms' })).not.toBeInTheDocument();
    expect(searches).toEqual([]);
  });

  it("puts the API's field errors on the form", async () => {
    server.use(
      http.get('*/api/rooms/availability', () =>
        problem(400, { code: 'validation_failed', errorCodes: { checkIn: ['checkin_in_past'] } }),
      ),
    );
    renderApp(searchPath);

    expect(await screen.findByText('Choose a check-in date from today onwards.')).toBeInTheDocument();
    expect(screen.getByLabelText('Check-in')).toHaveAttribute('aria-invalid', 'true');
  });

  it('shows a banner with Retry when the search fails', async () => {
    let calls = 0;
    server.use(
      http.get('*/api/rooms/availability', () => {
        calls += 1;
        return calls === 1
          ? problem(429, { code: 'rate_limited' }, { 'Retry-After': '2' })
          : HttpResponse.json(availability([...twoRooms]));
      }),
    );
    const { user } = renderApp(searchPath);

    expect(await screen.findByText('Too many searches. Wait 2 seconds and try again.')).toBeInTheDocument();
    // Retry stays disabled, counting down, until Retry-After has passed (ADR 0016).
    expect(screen.getByRole('button', { name: 'Retry in 2 s' })).toBeDisabled();
    const retry = await screen.findByRole('button', { name: 'Retry' }, { timeout: 4000 });
    expect(retry).toBeEnabled();
    await user.click(retry);

    expect(await screen.findByText('2 rooms available at Grand Hotel for 3 nights')).toBeInTheDocument();
  });

  it('sends a signed-out guest to login and books after coming back', async () => {
    serveAvailability();
    let request: unknown;
    server.use(
      http.post('*/api/bookings', async ({ request: req }) => {
        request = await req.json();
        const booking: Booking = {
          id: BOOKING_ID,
          guestId: GUEST1_ID,
          hotelId: 1,
          roomId: 6,
          roomNumber: '204',
          roomType: 'Deluxe',
          checkIn,
          checkOut,
          nights: 3,
          status: 'Confirmed',
          totalAmount: 300,
          currency: 'USD',
          createdAt: '2026-12-07T10:00:00Z',
          updatedAt: '2026-12-07T10:00:00Z',
        };
        return HttpResponse.json(booking, { status: 201 });
      }),
    );
    const { router, user, client } = renderApp(searchPath);

    await user.click(await screen.findByRole('button', { name: 'Sign in to book room 204' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login');
    });
    expect(router.state.location.search).toBe(`?returnTo=${encodeURIComponent(searchPath)}`);

    await signIn(user, 'guest1');
    await user.click(await screen.findByRole('button', { name: 'Book room 204' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/booking/${BOOKING_ID}`);
    });
    expect(request).toEqual({ roomId: 6, checkIn, checkOut, hotelId: 1 });
    expect(client.getQueryData(['booking', BOOKING_ID])).toMatchObject({ id: BOOKING_ID, status: 'Confirmed' });
  });

  it('refreshes the list when someone else books the room first', async () => {
    let rooms: AvailabilityResponse['rooms'] = [...twoRooms];
    server.use(
      http.get('*/api/rooms/availability', () => HttpResponse.json(availability(rooms))),
      http.post('*/api/bookings', () => {
        rooms = rooms.filter((room) => room.roomId !== 6);
        return problem(409, { code: 'room_unavailable' });
      }),
    );
    const { user } = renderApp(`/login?returnTo=${encodeURIComponent(searchPath)}`);
    await signIn(user, 'guest1');

    await user.click(await screen.findByRole('button', { name: 'Book room 204' }));

    expect(
      await screen.findByText('Room 204 was just booked by someone else. The list has been refreshed.'),
    ).toBeInTheDocument();
    expect(await screen.findByText('1 room available at Grand Hotel for 3 nights')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Room 204' })).not.toBeInTheDocument();
  });

  it('does not offer Book to staff, who book for a guest later (F-45)', async () => {
    serveAvailability();
    const { user } = renderApp(`/login?returnTo=${encodeURIComponent(searchPath)}`);
    await signIn(user, 'staff');

    expect(await screen.findByText(/Booking from this page is for guest accounts/)).toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Room 204' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Book/ })).not.toBeInTheDocument();
  });

  describe('filters (F-61)', () => {
    it('applies room type and price filters, sends them to the API and keeps them in the URL', async () => {
      const searches = serveAvailability();
      const { router, user } = renderApp(searchPath);
      expect(await screen.findByText('2 rooms available at Grand Hotel for 3 nights')).toBeInTheDocument();

      const filters = screen.getByRole('form', { name: 'Filter rooms' });
      await user.click(within(filters).getByRole('checkbox', { name: 'Suite' }));
      await user.click(within(filters).getByRole('checkbox', { name: 'Deluxe' }));
      await user.type(within(filters).getByLabelText('Lowest price per night (USD)'), '90');
      await user.type(within(filters).getByLabelText('Highest price per night (USD)'), '150.50');
      expect(searches).toHaveLength(1); // nothing is sent while choosing
      await user.click(within(filters).getByRole('button', { name: 'Apply filters' }));

      await waitFor(() => {
        expect(router.state.location.search).toBe(
          `?checkin=${checkIn}&checkout=${checkOut}&roomType=Deluxe&roomType=Suite&minPrice=90&maxPrice=150.50`,
        );
      });
      await waitFor(() => {
        expect(searches.at(-1)).toBe(
          `?checkin=${checkIn}&checkout=${checkOut}&roomType=Deluxe&roomType=Suite&minPrice=90&maxPrice=150.5`,
        );
      });

      await user.click(
        within(screen.getByRole('form', { name: 'Filter rooms' })).getByRole('button', { name: 'Clear filters' }),
      );
      await waitFor(() => {
        expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}`);
      });
      expect(screen.getByRole('checkbox', { name: 'Suite' })).not.toBeChecked();
    });

    it('checks the prices before applying them', async () => {
      const searches = serveAvailability();
      const { router, user } = renderApp(searchPath);
      await screen.findByText('2 rooms available at Grand Hotel for 3 nights');

      await user.type(screen.getByLabelText('Lowest price per night (USD)'), '150');
      await user.type(screen.getByLabelText('Highest price per night (USD)'), '90');
      await user.click(screen.getByRole('button', { name: 'Apply filters' }));

      expect(await screen.findByText('The highest price must not be below the lowest.')).toBeInTheDocument();
      expect(screen.getByLabelText('Highest price per night (USD)')).toHaveAttribute('aria-invalid', 'true');
      expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}`);
      expect(searches).toHaveLength(1);
    });

    it('keeps the filters for a new stay', async () => {
      const searches = serveAvailability();
      const { router, user } = renderApp(`${searchPath}&roomType=Suite`);
      expect(await screen.findByRole('checkbox', { name: 'Suite' })).toBeChecked();
      await screen.findByText('2 rooms available at Grand Hotel for 3 nights');

      const newCheckOut = addDays(today, 12);
      await user.clear(screen.getByLabelText('Check-out'));
      await user.type(screen.getByLabelText('Check-out'), newCheckOut);
      // By text: in jsdom AntD keeps the (hidden) loading icon of the first search, whose label joins the name.
      await user.click(screen.getByText('Search availability'));

      await waitFor(() => {
        expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${newCheckOut}&roomType=Suite`);
      });
      await waitFor(() => {
        expect(searches.at(-1)).toBe(`?checkin=${checkIn}&checkout=${newCheckOut}&roomType=Suite`);
      });
    });

    it('offers to clear the filters when nothing matches', async () => {
      serveAvailability([]);
      const { router, user } = renderApp(`${searchPath}&roomType=Suite&maxPrice=50`);

      expect(await screen.findByText('No rooms match these filters')).toBeInTheDocument();
      const empty = screen.getByText('No rooms match these filters').closest('.ant-empty');
      if (!(empty instanceof HTMLElement)) throw new Error('No empty state.');
      await user.click(within(empty).getByRole('button', { name: 'Clear filters' }));

      await waitFor(() => {
        expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}`);
      });
      expect(await screen.findByText('No rooms available for these dates')).toBeInTheDocument();
    });
  });
});

describe('/search hotel selector (F-72)', () => {
  it('lists the hotels in a labelled select that defaults to the Grand Hotel', async () => {
    serveAvailability();
    renderApp(searchPath);

    const select = await screen.findByRole('combobox', { name: 'Hotel' });
    expect(select).toHaveValue('1');
    expect(
      within(select)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Grand Hotel, Tel Aviv', 'Red Sea Resort, Eilat']);
  });

  it('writes the hotel to the URL, keeps the stay and sends hotelId with the search', async () => {
    const searches = serveAvailability();
    const { router, user } = renderApp(searchPath);

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Hotel' }), 'Red Sea Resort, Eilat');

    await waitFor(() => {
      expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}&hotelId=2`);
    });
    await waitFor(() => {
      expect(searches).toContain(`?checkin=${checkIn}&checkout=${checkOut}&hotelId=2`);
    });
    // The default hotel is the absence of the parameter, and sends none.
    await user.selectOptions(screen.getByRole('combobox', { name: 'Hotel' }), 'Grand Hotel, Tel Aviv');
    await waitFor(() => {
      expect(router.state.location.search).toBe(`?checkin=${checkIn}&checkout=${checkOut}`);
    });
  });

  it('starts from the hotel in a shared link', async () => {
    const searches = serveAvailability();
    renderApp(`${searchPath}&hotelId=2`);

    expect(await screen.findByRole('combobox', { name: 'Hotel' })).toHaveValue('2');
    expect(await screen.findByText('2 rooms available at Red Sea Resort for 3 nights')).toBeInTheDocument();
    expect(searches).toEqual([`?checkin=${checkIn}&checkout=${checkOut}&hotelId=2`]);
  });

  it.each(['abc', '0', '-3', '2.5', '1e3x'])('falls back to hotel 1 for a malformed hotelId (%s)', async (bad) => {
    const searches = serveAvailability();
    renderApp(`${searchPath}&hotelId=${bad}`);

    expect(await screen.findByRole('combobox', { name: 'Hotel' })).toHaveValue('1');
    expect(await screen.findByText('2 rooms available at Grand Hotel for 3 nights')).toBeInTheDocument();
    expect(searches).toEqual([`?checkin=${checkIn}&checkout=${checkOut}`]);
  });

  it('falls back to hotel 1 for a hotelId the list does not know, without asking the API for it', async () => {
    const searches = serveAvailability();
    renderApp(`${searchPath}&hotelId=99`);

    expect(await screen.findByRole('combobox', { name: 'Hotel' })).toHaveValue('1');
    expect(await screen.findByText('2 rooms available at Grand Hotel for 3 nights')).toBeInTheDocument();
    expect(searches).toEqual([`?checkin=${checkIn}&checkout=${checkOut}`]);
  });

  it('keeps working with hotel 1 and shows no selector or error when the hotels request fails', async () => {
    server.use(http.get('*/api/hotels', () => problem(500, { code: 'server_error' })));
    const searches = serveAvailability();
    renderApp(`${searchPath}&hotelId=2`);

    expect(await screen.findByText('2 rooms available at Hotel 1 for 3 nights')).toBeInTheDocument();
    expect(searches).toEqual([`?checkin=${checkIn}&checkout=${checkOut}`]);
    expect(screen.queryByRole('combobox', { name: 'Hotel' })).not.toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent(
      "We couldn't load the hotel list, so we're showing the Grand Hotel.",
    );
  });

  it('shows no fallback notice without a hotelId, even when the hotels request fails', async () => {
    server.use(http.get('*/api/hotels', () => problem(500, { code: 'server_error' })));
    serveAvailability();
    renderApp(searchPath);

    expect(await screen.findByText('2 rooms available at Hotel 1 for 3 nights')).toBeInTheDocument();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
  });

  it('books in the selected hotel', async () => {
    let request: unknown;
    serveAvailability();
    server.use(
      http.post('*/api/bookings', async ({ request: incoming }) => {
        request = await incoming.json();
        return HttpResponse.json(
          {
            id: BOOKING_ID,
            guestId: GUEST1_ID,
            hotelId: 2,
            roomId: 6,
            roomNumber: '204',
            roomType: 'Deluxe',
            checkIn,
            checkOut,
            nights: 3,
            status: 'Confirmed',
            totalAmount: 300,
            currency: 'USD',
            createdAt: '2026-12-07T10:00:00Z',
            updatedAt: '2026-12-07T10:00:00Z',
          },
          { status: 201 },
        );
      }),
    );
    const { router, user } = renderApp(`/login?returnTo=${encodeURIComponent(`${searchPath}&hotelId=2`)}`);
    await signIn(user, 'guest1');
    await user.click(await screen.findByRole('button', { name: 'Book room 204' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/booking/${BOOKING_ID}`);
    });
    expect(request).toEqual({ roomId: 6, checkIn, checkOut, hotelId: 2 });
  });
});
