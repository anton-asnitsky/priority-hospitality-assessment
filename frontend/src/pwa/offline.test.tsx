import { onlineManager } from '@tanstack/react-query';
import { act, screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { memoryStore } from '../test/memoryStore.ts';
import { renderApp, signIn } from '../test/render.tsx';
import { addDays, hotelToday } from '../shared/lib/hotelTime.ts';
import { demoBooking, GUEST1_ID, server } from '../test/server.ts';
import { parseSnapshot, SNAPSHOT_VERSION } from './offlineStore.ts';

const ID = '0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d';
const OTHER_ID = '0194a2d7-3b1e-7f4c-a5d6-000000000009';
const searchPath = `/search?checkin=${addDays(hotelToday(), 10)}&checkout=${addDays(hotelToday(), 13)}`;

function goOffline() {
  act(() => {
    onlineManager.setOnline(false);
  });
}

/** What a guest1 visit to booking ID leaves on the device. */
function savedVisit(dataUpdatedAt = Date.now()) {
  const queryKey = ['booking', ID];
  return {
    version: SNAPSHOT_VERSION,
    owner: { username: 'guest1', guestId: GUEST1_ID },
    queries: [
      {
        queryKey,
        queryHash: JSON.stringify(queryKey),
        state: {
          data: demoBooking(ID),
          dataUpdateCount: 1,
          dataUpdatedAt,
          error: null,
          errorUpdateCount: 0,
          errorUpdatedAt: 0,
          fetchFailureCount: 0,
          fetchFailureReason: null,
          fetchMeta: null,
          isInvalidated: false,
          status: 'success',
          fetchStatus: 'idle',
        },
      },
    ],
  };
}

async function signInAndOpen(store: ReturnType<typeof memoryStore>, username: string, path = `/booking/${ID}`) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`, { offlineStore: store });
  await signIn(view.user, username);
  return view;
}

describe('saving bookings for offline use (F-67)', () => {
  it("saves a guest's viewed booking and deletes it on sign-out", async () => {
    const store = memoryStore();
    const { user } = await signInAndOpen(store, 'guest1');
    await screen.findByRole('heading', { level: 1, name: 'Booking for room 204' });

    await waitFor(() => {
      expect(parseSnapshot(store.value)?.queries.map((query) => query.queryKey)).toEqual([['booking', ID]]);
    });
    expect(parseSnapshot(store.value)?.owner).toEqual({ username: 'guest1', guestId: GUEST1_ID });
    expect(JSON.stringify(store.value)).not.toContain('token-guest1');

    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    await waitFor(() => {
      expect(store.value).toBeUndefined();
    });
  });

  it('never saves what staff open', async () => {
    const store = memoryStore();
    await signInAndOpen(store, 'staff');
    await screen.findByRole('heading', { level: 1, name: 'Booking for room 204' });
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(store.value).toBeUndefined();
  });

  it('deletes saved bookings when a different user signs in', async () => {
    const store = memoryStore(savedVisit());
    await signInAndOpen(store, 'guest2', '/search');
    await waitFor(() => {
      expect(store.value).toBeUndefined();
    });
  });

  it('drops a saved booking the API no longer shows to the guest', async () => {
    const store = memoryStore(savedVisit());
    server.use(
      http.get(`*/api/bookings/${ID}`, () =>
        HttpResponse.json(
          { status: 404, code: 'booking_not_found', traceId: '00-abc-01' },
          { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    await signInAndOpen(store, 'guest1');
    await screen.findByText('Booking not found');
    await waitFor(() => {
      expect(store.value).toBeUndefined();
    });
  });

  it('ignores an unreadable record and deletes it', async () => {
    const store = memoryStore({ version: 99 });
    renderApp('/search', { offlineStore: store });
    await waitFor(() => {
      expect(store.value).toBeUndefined();
    });
  });
});

describe('offline with a session', () => {
  it('keeps the booking on screen, read-only, with the time it was saved', async () => {
    const store = memoryStore();
    await signInAndOpen(store, 'guest1');
    await screen.findByRole('form', { name: 'Edit dates' });

    goOffline();

    expect(screen.getByText("You're offline")).toBeInTheDocument();
    expect(screen.getByText(/^Saved on this device /)).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Edit dates' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel booking' })).not.toBeInTheDocument();
    expect(
      screen.getByText("You're offline. Editing and cancelling are unavailable until you reconnect."),
    ).toBeInTheDocument();

    act(() => {
      onlineManager.setOnline(true);
    });
    expect(await screen.findByRole('form', { name: 'Edit dates' })).toBeInTheDocument();
    expect(screen.queryByText("You're offline")).not.toBeInTheDocument();
  });

  it('says a page that was never opened is not saved, instead of loading forever', async () => {
    const { router } = await signInAndOpen(memoryStore(), 'guest1', `/guest/${GUEST1_ID}`);
    await screen.findByRole('heading', { level: 1, name: 'Hello, guest1' });
    goOffline();
    await act(() => router.navigate(`/booking/${OTHER_ID}`));
    expect(await screen.findByText('Not saved on this device')).toBeInTheDocument();
  });

  it('disables the data export and erasure', async () => {
    await signInAndOpen(memoryStore(), 'guest1', `/guest/${GUEST1_ID}`);
    await screen.findByRole('button', { name: 'Download my data' });
    goOffline();
    expect(screen.getByRole('button', { name: 'Download my data' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Erase my data' })).toBeDisabled();
  });
});

describe('offline without a session (after a reload)', () => {
  it("shows the device owner's saved booking read-only, and removes it on request", async () => {
    const store = memoryStore(savedVisit());
    onlineManager.setOnline(false);
    const { user } = renderApp(`/booking/${ID}`, { offlineStore: store });

    expect(await screen.findByRole('heading', { level: 1, name: 'Booking for room 204' })).toBeInTheDocument();
    expect(screen.getByText(/^Showing the bookings saved on this device for guest1\./)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Back to my bookings' })).toHaveAttribute('href', `/guest/${GUEST1_ID}`);
    expect(screen.queryByRole('form', { name: 'Edit dates' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sign out' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Remove saved bookings' }));
    expect(await screen.findByText('Saved bookings were removed from this device.')).toBeInTheDocument();
    expect(store.value).toBeUndefined();
    expect(screen.queryByRole('heading', { level: 1, name: 'Booking for room 204' })).not.toBeInTheDocument();
  });

  it('shows the saved history on the guest page without the data section', async () => {
    const store = memoryStore(savedVisit());
    onlineManager.setOnline(false);
    renderApp(`/me`, { offlineStore: store });
    expect(await screen.findByRole('heading', { level: 1, name: 'Hello, guest1' })).toBeInTheDocument();
    // Only the booking was saved, not the history.
    expect(screen.getByText('Not saved on this device')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Download my data' })).not.toBeInTheDocument();
  });

  it('asks for a sign-in once the connection is back', async () => {
    const store = memoryStore(savedVisit());
    onlineManager.setOnline(false);
    const { router } = renderApp(`/booking/${ID}`, { offlineStore: store });
    await screen.findByRole('heading', { level: 1, name: 'Booking for room 204' });

    act(() => {
      onlineManager.setOnline(true);
    });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login');
    });
    expect(store.value).toBeDefined();
  });

  it('with nothing saved, sends the visitor to a sign-in that explains it needs a connection', async () => {
    onlineManager.setOnline(false);
    const { router } = renderApp(`/booking/${ID}`, { offlineStore: memoryStore() });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login');
    });
    expect(
      await screen.findByText("Signing in needs a connection. Try again when you're back online."),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sign in' })).toBeDisabled();
  });

  it('without a session shows only what was saved in the last 24 hours (RR-27), but keeps the rest', async () => {
    const store = memoryStore(savedVisit(Date.now() - 2 * 24 * 60 * 60 * 1000));
    onlineManager.setOnline(false);
    const { router } = renderApp(`/booking/${ID}`, { offlineStore: store });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login');
    });
    expect(store.value).toBeDefined();
  });

  it('does not show expired saved bookings', async () => {
    const store = memoryStore(savedVisit(Date.now() - 8 * 24 * 60 * 60 * 1000));
    onlineManager.setOnline(false);
    const { router } = renderApp(`/booking/${ID}`, { offlineStore: store });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login');
    });
    expect(store.value).toBeUndefined();
  });
});

describe('search offline', () => {
  it('says searching needs a connection instead of loading forever', async () => {
    onlineManager.setOnline(false);
    renderApp(searchPath, { offlineStore: memoryStore() });
    expect(
      await screen.findByText("Searching needs a connection. Try again when you're back online."),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText('Loading rooms…')).not.toBeInTheDocument();
  });

  it('keeps loaded results visible but not bookable', async () => {
    server.use(
      http.get('*/api/rooms/availability', ({ request }) => {
        const url = new URL(request.url);
        return HttpResponse.json({
          checkIn: url.searchParams.get('checkin'),
          checkOut: url.searchParams.get('checkout'),
          nights: 3,
          currency: 'USD',
          rooms: [{ roomId: 6, roomNumber: '204', roomType: 'Deluxe', nightlyRate: 100, totalPrice: 300 }],
        });
      }),
    );
    await signInAndOpen(memoryStore(), 'guest1', searchPath);
    const results = await screen.findByRole('list');
    goOffline();
    expect(
      screen.getByText("You're offline. These results may be out of date, and booking is unavailable."),
    ).toBeInTheDocument();
    const buttons = within(results).getAllByRole('button');
    expect(buttons.length).toBeGreaterThan(0);
    for (const button of buttons) expect(button).toBeDisabled();
    expect(within(results).getByText('Unavailable offline')).toBeInTheDocument();
  });
});
