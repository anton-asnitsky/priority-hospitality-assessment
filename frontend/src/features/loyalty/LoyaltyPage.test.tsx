import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { LedgerEntry, LedgerPage, LoyaltyMember, Tier } from '../../api/generated-loyalty/model/index.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { GUEST1_ID, server } from '../../test/server.ts';

const BOOKING_ID = '0194a2d7-3b1e-7f4c-a5d6-000000000001';

const tiers: Tier[] = [
  { tier: 'Silver', minPoints: 5000, discountPercent: 2, lateCheckout: false },
  { tier: 'Gold', minPoints: 10000, discountPercent: 5, lateCheckout: true },
  { tier: 'Platinum', minPoints: 25000, discountPercent: 10, lateCheckout: true },
];

const silverMember: LoyaltyMember = {
  guestId: GUEST1_ID,
  tier: tiers[0] ?? null,
  pointsBalance: 6500,
  pendingPoints: 3000,
  nextTier: tiers[1] ?? null,
  pointsToNextTier: 3500,
  updatedAt: '2026-11-20T10:00:00Z',
};

function entry(id: number, overrides: Partial<LedgerEntry> = {}): LedgerEntry {
  return {
    id,
    kind: 'Earn',
    points: 3000,
    bookingId: BOOKING_ID,
    stayCheckOut: '2027-01-12',
    pending: true,
    reasonCode: null,
    actorRole: null,
    occurredAt: '2026-11-20T10:00:00Z',
    ...overrides,
  };
}

function serveLoyalty({
  member = silverMember,
  memberStatus = 200,
  memberCode = 'forbidden',
  entries = [
    entry(3),
    entry(2, { kind: 'Reverse', points: -1500, pending: false }),
    entry(1, {
      kind: 'Manual',
      points: 5000,
      bookingId: null,
      stayCheckOut: null,
      pending: false,
      reasonCode: 'Goodwill',
      actorRole: 'Admin',
    }),
  ],
  total = entries.length,
}: {
  member?: LoyaltyMember;
  memberStatus?: number;
  memberCode?: string;
  entries?: LedgerEntry[];
  total?: number;
} = {}) {
  const ledgerPages: string[] = [];
  server.use(
    http.get('*/api/loyalty/tiers', () => HttpResponse.json(tiers)),
    http.get(`*/api/loyalty/members/:guestId`, () =>
      memberStatus === 200
        ? HttpResponse.json(member)
        : HttpResponse.json(
            { status: memberStatus, code: memberCode },
            { status: memberStatus, headers: { 'Content-Type': 'application/problem+json' } },
          ),
    ),
    http.get(`*/api/loyalty/members/:guestId/ledger`, ({ request }) => {
      const url = new URL(request.url);
      ledgerPages.push(url.searchParams.get('page') ?? '');
      const body: LedgerPage = { items: entries, page: Number(url.searchParams.get('page')), pageSize: 20, total };
      return HttpResponse.json(body);
    }),
  );
  return ledgerPages;
}

async function openAs(username: string, guestId = GUEST1_ID) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(`/guest/${guestId}/loyalty`)}`);
  await signIn(view.user, username);
  return view;
}

describe('/guest/:id/loyalty', () => {
  it('shows the tier, balances, progress, benefits and the ledger to the owner guest', async () => {
    serveLoyalty();
    await openAs('guest1');

    expect(await screen.findByRole('heading', { level: 1, name: 'Your loyalty points' })).toBeInTheDocument();
    const summary = await screen.findByRole('region', { name: 'Your tier' });
    expect(within(summary).getByText('Silver')).toBeInTheDocument();
    expect(within(summary).getByText('6,500')).toBeInTheDocument();
    expect(within(summary).getByText('3,000')).toBeInTheDocument();
    expect(within(summary).getByText('3,500 points to Gold')).toBeInTheDocument();
    expect(within(summary).getByRole('progressbar', { name: 'Progress to Gold' })).toBeInTheDocument();
    expect(within(summary).getByText('2% off the nightly rate')).toBeInTheDocument();
    expect(within(summary).queryByText('Late checkout on request')).not.toBeInTheDocument();

    expect(screen.getByText('From 25,000 points')).toBeInTheDocument();

    const history = await screen.findByRole('list', { name: 'Points history' });
    expect(within(history).getAllByRole('listitem')).toHaveLength(3);
    expect(within(history).getByText('Stay booked')).toBeInTheDocument();
    expect(within(history).getByText('Stay cancelled')).toBeInTheDocument();
    expect(within(history).getByText('Adjustment by the hotel')).toBeInTheDocument();
    expect(within(history).getByText('Goodwill')).toBeInTheDocument();
    expect(within(history).getByText(/Posts on/)).toBeInTheDocument();
    expect(within(history).getAllByRole('link', { name: 'View booking' })[0]).toHaveAttribute(
      'href',
      `/booking/${BOOKING_ID}`,
    );
    expect(screen.getByRole('link', { name: 'Back to bookings' })).toHaveAttribute('href', `/guest/${GUEST1_ID}`);
  });

  it('says the top tier is held at Platinum', async () => {
    serveLoyalty({
      member: { ...silverMember, tier: tiers[2] ?? null, nextTier: null, pointsToNextTier: null, pointsBalance: 30000 },
      entries: [],
    });
    await openAs('guest1');

    expect(await screen.findByText('You hold the highest tier.')).toBeInTheDocument();
    expect(screen.getAllByText('Late checkout on request').length).toBeGreaterThan(0);
    expect(await screen.findByText('No points yet. Book a stay to start earning.')).toBeInTheDocument();
  });

  it('pages through a long ledger', async () => {
    const pages = serveLoyalty({ total: 45 });
    const { user } = await openAs('guest1');

    await screen.findByText('Stay booked');
    // At the test's narrow width the pagination is the compact "1 / 3" form.
    const next = document.querySelector<HTMLElement>('.ant-pagination-next .ant-pagination-item-link');
    expect(next).not.toBeNull();
    if (next) await user.click(next);
    await waitFor(() => {
      expect(pages).toContain('2');
    });
  });

  it('lets staff read any member', async () => {
    serveLoyalty();
    await openAs('staff');

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest loyalty' })).toBeInTheDocument();
    expect(await screen.findByText('6,500')).toBeInTheDocument();
  });

  it("refuses another guest's account", async () => {
    serveLoyalty({ memberStatus: 403 });
    await openAs('guest1', '0193f1c2-8d4e-7b3a-9f10-000000000099');

    expect(await screen.findByRole('heading', { name: 'Not your loyalty account' })).toBeInTheDocument();
  });

  it('says an erased member does not exist', async () => {
    serveLoyalty({ memberStatus: 404, memberCode: 'member_erased' });
    await openAs('guest1');

    expect(await screen.findByRole('heading', { name: 'No loyalty account' })).toBeInTheDocument();
  });

  it.each([
    [404, 'not_found'],
    [502, 'bad_gateway'],
    [503, 'service_unavailable'],
  ])('says loyalty is unavailable when the service answers %i (not deployed)', async (status, code) => {
    serveLoyalty({ memberStatus: status, memberCode: code });
    await openAs('guest1');

    expect(await screen.findByRole('alert')).toHaveTextContent('Loyalty points are not available');
  });

  it('offers a retry when the ledger fails and marks the current tier', async () => {
    serveLoyalty();
    let fail = true;
    server.use(
      http.get('*/api/loyalty/members/:guestId/ledger', () =>
        fail
          ? HttpResponse.json({ status: 500, code: 'internal_error' }, { status: 500 })
          : HttpResponse.json({ items: [entry(1)], page: 1, pageSize: 20, total: 1 } satisfies LedgerPage),
      ),
    );
    const { user } = await openAs('guest1');

    expect(await screen.findByText('Your tier', { selector: '.ant-tag' })).toBeInTheDocument();
    const alert = (await screen.findAllByRole('alert')).find((node) =>
      node.textContent.includes('Could not load the loyalty points.'),
    );
    expect(alert).toBeDefined();
    fail = false;
    if (alert) await user.click(within(alert).getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('Stay booked')).toBeInTheDocument();
  });

  it('says the tiers could not load', async () => {
    serveLoyalty();
    server.use(
      http.get('*/api/loyalty/tiers', () =>
        HttpResponse.json({ status: 500, code: 'internal_error' }, { status: 500 }),
      ),
    );
    await openAs('guest1');

    expect((await screen.findAllByText(/Could not load the tiers/)).length).toBeGreaterThan(0);
  });

  it('treats a malformed id as not found', async () => {
    serveLoyalty();
    await openAs('guest1', 'not-a-uuid');

    expect(await screen.findByRole('heading', { name: 'No loyalty account' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Search rooms' })).toHaveAttribute('href', '/search');
  });

  it('links to the loyalty page from the guest page', async () => {
    serveLoyalty();
    server.use(
      http.get(`*/api/guests/${GUEST1_ID}/bookings`, () =>
        HttpResponse.json({ items: [], page: 1, pageSize: 100, totalCount: 0 }),
      ),
    );
    const view = renderApp(`/login?returnTo=${encodeURIComponent(`/guest/${GUEST1_ID}`)}`);
    await signIn(view.user, 'guest1');

    await view.user.click(await screen.findByRole('link', { name: 'Loyalty points' }));
    expect(await screen.findByRole('heading', { level: 1, name: 'Your loyalty points' })).toBeInTheDocument();
  });
});
