import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { BookingTrend, OccupancyReport, RevenueReport } from '../../api/generated-analytics/model/index.ts';
import { addDays, hotelToday } from '../../shared/lib/hotelTime.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { server } from '../../test/server.ts';

const today = hotelToday();
const from = addDays(today, -14);
const to = addDays(today, 14);

function occupancy(range: { from: string; to: string }): OccupancyReport {
  return {
    hotelId: 1,
    ...range,
    averagePercent: 37.5,
    days: [
      { date: range.from, roomsSold: 6, roomsAvailable: 12, percent: 50 },
      { date: addDays(range.from, 1), roomsSold: 3, roomsAvailable: 12, percent: 25 },
    ],
  };
}

function trend(range: { from: string; to: string }): BookingTrend {
  return {
    hotelId: 1,
    ...range,
    interval: 'day',
    totalCreated: 7,
    totalCancelled: 2,
    days: [
      { date: range.from, created: 4, cancelled: 0 },
      { date: addDays(range.from, 1), created: 3, cancelled: 2 },
    ],
  };
}

function revenue(range: { from: string; to: string }): RevenueReport {
  return {
    hotelId: 1,
    ...range,
    groupBy: 'roomType',
    lines: [
      { roomType: 'Standard', currency: 'USD', nights: 4, revenue: 400 },
      { roomType: 'Deluxe', currency: 'USD', nights: 0, revenue: 0 },
      { roomType: 'Suite', currency: 'USD', nights: 2, revenue: 500.5 },
    ],
  };
}

/** analytics-api as the gateway exposes it; records every request's URL and token. */
function serveAnalytics(status = 200) {
  const requests: { path: string; from: string | null; to: string | null; auth: string | null }[] = [];
  const respond =
    (build: (range: { from: string; to: string }) => OccupancyReport | BookingTrend | RevenueReport) =>
    ({ request }: { request: Request }) => {
      const url = new URL(request.url);
      const range = { from: url.searchParams.get('from') ?? '', to: url.searchParams.get('to') ?? '' };
      requests.push({ path: url.pathname, ...range, auth: request.headers.get('Authorization') });
      return status === 200
        ? HttpResponse.json(build(range))
        : HttpResponse.json({ status, code: status === 403 ? 'forbidden' : 'unavailable' }, { status });
    };
  server.use(
    http.get('*/api/analytics/occupancy', respond(occupancy)),
    http.get('*/api/analytics/bookings/trend', respond(trend)),
    http.get('*/api/analytics/revenue', respond(revenue)),
  );
  return requests;
}

async function openAs(username: string, path = '/analytics') {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`);
  await signIn(view.user, username);
  return view;
}

describe('/analytics', () => {
  it('shows Staff the KPIs, charts and tables for the default range', async () => {
    const requests = serveAnalytics();
    const { user } = await openAs('staff');

    expect(await screen.findByRole('heading', { level: 1, name: 'Analytics' })).toBeInTheDocument();
    const summary = await screen.findByRole('region', { name: 'Summary' });
    expect(await within(summary).findByText('37.5%')).toBeInTheDocument();
    expect(within(summary).getByText('7')).toBeInTheDocument();
    expect(within(summary).getByText('2')).toBeInTheDocument();
    expect(within(summary).getByText('$900.50')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Occupancy per night, average 37.5%' })).toBeInTheDocument();
    expect(
      screen.getByRole('img', { name: 'Bookings and cancellations per day: 7 made, 2 cancelled' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Revenue by room type' })).toBeInTheDocument();
    expect(screen.getAllByTestId('bar-occupancy')).toHaveLength(2);
    expect(screen.getAllByTestId('bar-created')).toHaveLength(2);

    await user.click(screen.getByText('Revenue table', { selector: 'summary' }));
    const table = screen.getByRole('table', { name: 'Revenue table' });
    expect(within(table).getByRole('rowheader', { name: 'Suite' })).toBeInTheDocument();
    expect(within(table).getByText('$500.50')).toBeInTheDocument();

    expect(new Set(requests.map((r) => r.path))).toEqual(
      new Set(['/api/analytics/occupancy', '/api/analytics/bookings/trend', '/api/analytics/revenue']),
    );
    expect(requests.every((r) => r.from === from && r.to === to && r.auth === 'Bearer token-staff')).toBe(true);
  });

  it('loads the range typed in, keeps it in the URL, and refuses a reversed one', async () => {
    const requests = serveAnalytics();
    const { user, router } = await openAs('admin');
    await screen.findByRole('img', { name: /average 37.5%/ });

    await user.clear(screen.getByLabelText('From'));
    await user.type(screen.getByLabelText('From'), '2027-01-10');
    await user.clear(screen.getByLabelText('To'));
    await user.type(screen.getByLabelText('To'), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Show' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The end date must not be before the start date.');
    expect(requests.some((r) => r.from === '2027-01-10')).toBe(false);

    await user.clear(screen.getByLabelText('To'));
    await user.type(screen.getByLabelText('To'), '2027-01-20');
    await user.click(screen.getByRole('button', { name: 'Show' }));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?from=2027-01-10&to=2027-01-20');
    });
    await waitFor(() => {
      expect(requests.filter((r) => r.from === '2027-01-10' && r.to === '2027-01-20')).toHaveLength(3);
    });
  });

  it('applies a preset', async () => {
    const requests = serveAnalytics();
    const { user } = await openAs('staff');
    await screen.findByRole('img', { name: /average 37.5%/ });

    await user.click(screen.getByRole('button', { name: 'Next 90 days' }));

    await waitFor(() => {
      expect(requests.some((r) => r.from === today && r.to === addDays(today, 89))).toBe(true);
    });
    expect(screen.getByLabelText('To')).toHaveValue(addDays(today, 89));
  });

  it('says so when analytics-api is not running (core mode)', async () => {
    serveAnalytics(503);
    await openAs('staff');

    expect(await screen.findByText('Analytics is not running')).toBeInTheDocument();
  });

  it('shows the API refusal for a hotel the user may not read', async () => {
    serveAnalytics(403);
    await openAs('staff');

    expect(await screen.findByText('Staff and admins only')).toBeInTheDocument();
  });

  it('is linked for Staff and Admin only; guests are sent to search', async () => {
    serveAnalytics();
    const { router } = await openAs('guest1');

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/search');
    });
    expect(screen.queryByRole('link', { name: 'Analytics' })).not.toBeInTheDocument();
  });

  it('shows the link to staff', async () => {
    serveAnalytics();
    await openAs('staff', '/search');

    expect(await screen.findByRole('link', { name: 'Analytics' })).toHaveAttribute('href', '/analytics');
  });
});
