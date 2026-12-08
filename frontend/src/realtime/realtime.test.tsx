import { act, screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { setLanguage } from '../i18n/index.ts';
import { fakeHub } from '../test/fakeHub.ts';
import { renderApp, signIn } from '../test/render.tsx';
import { demoBooking, GUEST1_ID, server } from '../test/server.ts';

const ID = '0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d';
const OTHER = '0194a2d7-3b1e-7f4c-a5d6-000000000001';

/** One booking whose status a test can change "elsewhere"; counts the reads. */
function serveBooking() {
  let current = { ...demoBooking(ID), checkIn: '2099-01-10', checkOut: '2099-01-13' };
  const reads = { booking: 0, history: 0 };
  server.use(
    http.get(`*/api/bookings/${ID}`, () => {
      reads.booking += 1;
      return HttpResponse.json(current);
    }),
    http.get(`*/api/guests/${GUEST1_ID}/bookings`, () => {
      reads.history += 1;
      return HttpResponse.json({ items: [current], page: 1, pageSize: 100, totalCount: 1 });
    }),
  );
  return {
    reads,
    change: (status: string) => {
      current = { ...current, status, updatedAt: '2026-12-08T10:00:00Z' };
    },
  };
}

async function open(path: string, username = 'guest1') {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`);
  await signIn(view.user, username);
  return view;
}

describe('real-time booking updates (F-66)', () => {
  it('connects only once signed in, with the session token, and stops on sign-out', async () => {
    serveBooking();
    const view = renderApp('/login');
    expect(fakeHub.connects).toBe(0);

    await signIn(view.user, 'guest1');
    await waitFor(() => {
      expect(fakeHub.connected).toBe(true);
    });
    expect(fakeHub.token).toBeTruthy();

    await view.user.click(screen.getByRole('button', { name: 'Sign out' }));
    await waitFor(() => {
      expect(fakeHub.stops).toBe(1);
    });
    expect(fakeHub.connects).toBe(1);
  });

  it('updates the booking page when the booking is cancelled elsewhere, and says so', async () => {
    const booking = serveBooking();
    await open(`/booking/${ID}`);
    expect(await screen.findByText('Live updates on')).toBeInTheDocument();
    expect(screen.getByText('Confirmed')).toBeInTheDocument();

    booking.change('Cancelled');
    act(() => {
      fakeHub.push({ bookingId: ID, status: 'Cancelled', version: 2 });
    });

    expect(
      await screen.findByText('This booking was cancelled elsewhere. It can no longer be changed.'),
    ).toBeInTheDocument();
    expect(await screen.findByText('This booking is cancelled and can no longer be changed.')).toBeInTheDocument();
    expect(screen.getByText('Cancelled', { selector: '.ant-tag' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel booking' })).not.toBeInTheDocument();
  });

  it('ignores pushes about other bookings on the booking page', async () => {
    const booking = serveBooking();
    await open(`/booking/${ID}`);
    await screen.findByText('Live updates on');
    const before = booking.reads.booking;

    act(() => {
      fakeHub.push({ bookingId: OTHER, status: 'Cancelled', version: 2 });
    });

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(booking.reads.booking).toBe(before);
    expect(screen.queryByText(/elsewhere/)).not.toBeInTheDocument();
  });

  it('does not report the page’s own cancellation as a change from elsewhere', async () => {
    const booking = serveBooking();
    server.use(
      http.delete(`*/api/bookings/${ID}`, () => {
        booking.change('Cancelled');
        // The in-process push arrives before the response (it follows the commit).
        fakeHub.push({ bookingId: ID, status: 'Cancelled', version: 2 });
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const view = await open(`/booking/${ID}`);
    await view.user.click(await screen.findByRole('button', { name: 'Cancel booking' }));
    await view.user.click(await screen.findByRole('button', { name: 'Yes, cancel booking' }));

    expect(await screen.findByText('Booking cancelled.')).toBeInTheDocument();
    expect(
      screen.queryByText('This booking was cancelled elsewhere. It can no longer be changed.'),
    ).not.toBeInTheDocument();
  });

  it('updates the guest history and announces the changed booking', async () => {
    const booking = serveBooking();
    await open(`/guest/${GUEST1_ID}`);
    expect(await screen.findByText('Live updates on')).toBeInTheDocument();
    expect(await screen.findByRole('tab', { name: /Upcoming/ })).toBeInTheDocument();

    booking.change('Cancelled');
    act(() => {
      fakeHub.push({ bookingId: ID, status: 'Cancelled', version: 2 });
    });

    expect(await screen.findByText('The booking for room 204 was cancelled elsewhere.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByRole('tab', { name: /Cancelled/ })).toHaveTextContent('1');
    });
  });

  it('re-reads what is shown after a reconnect, and shows the connection state', async () => {
    const booking = serveBooking();
    await open(`/booking/${ID}`);
    await screen.findByText('Live updates on');

    act(() => {
      fakeHub.state('reconnecting');
    });
    expect(screen.getByText('Reconnecting live updates…')).toBeInTheDocument();

    const before = booking.reads.booking;
    act(() => {
      fakeHub.reconnected();
    });
    expect(await screen.findByText('Live updates on')).toBeInTheDocument();
    await waitFor(() => {
      expect(booking.reads.booking).toBeGreaterThan(before);
    });

    act(() => {
      fakeHub.state('disconnected');
    });
    expect(screen.getByText('Live updates paused, retrying')).toBeInTheDocument();
  });

  it('shows the connection state in Hebrew', async () => {
    serveBooking();
    await open(`/booking/${ID}`);
    await screen.findByText('Live updates on');

    await act(async () => {
      await setLanguage('he', { remember: false });
    });
    expect(await screen.findByText('עדכונים בזמן אמת פעילים')).toBeInTheDocument();
    await act(async () => {
      await setLanguage('en', { remember: false });
    });
  });
});
