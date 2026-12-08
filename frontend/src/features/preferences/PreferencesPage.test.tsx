import { act, screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it } from 'vitest';
import type { GuestPreferences, UpdateGuestPreferencesRequest } from '../../api/generated/model/index.ts';
import { setLanguage } from '../../i18n/index.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { emptyPreferences, GUEST1_ID, server } from '../../test/server.ts';

const BOOKING_ID = '0193f1c2-aaaa-7bbb-8ccc-000000000070';

const saved: GuestPreferences = {
  guestId: GUEST1_ID,
  roomType: 'Suite',
  floor: 'High',
  bedType: 'King',
  dietaryRestrictions: ['Vegetarian', 'NutAllergy'],
  dietaryConsentAt: '2027-01-02T09:15:22Z',
  updatedAt: '2027-01-02T09:15:22Z',
};

function problem(status: number, code: string, errorCodes?: Record<string, string[]>) {
  return HttpResponse.json(
    { status, code, ...(errorCodes ? { errorCodes } : {}) },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

async function openAs(username: string, path: string) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(path)}`);
  await signIn(view.user, username);
  return view;
}

afterEach(async () => {
  await setLanguage('en', { remember: false });
});

describe('Stay preferences (F-70)', () => {
  it('lets the guest choose room preferences and asks for consent before keeping dietary restrictions', async () => {
    let body: UpdateGuestPreferencesRequest | undefined;
    server.use(
      http.put(`*/api/guests/${GUEST1_ID}/preferences`, async ({ request }) => {
        body = (await request.json()) as UpdateGuestPreferencesRequest;
        return HttpResponse.json({ ...saved, dietaryRestrictions: ['Vegetarian'] });
      }),
    );
    const { user } = await openAs('guest1', `/guest/${GUEST1_ID}/preferences`);

    expect(await screen.findByRole('heading', { level: 1, name: 'Stay preferences' })).toBeInTheDocument();
    await user.click(within(await screen.findByRole('group', { name: 'Room type' })).getByText('Suite'));
    await user.click(within(screen.getByRole('group', { name: 'Floor' })).getByText('High floor'));
    await user.click(within(screen.getByRole('group', { name: 'Bed' })).getByText('King bed'));
    await user.click(screen.getByRole('checkbox', { name: 'Vegetarian' }));
    await user.click(screen.getByRole('button', { name: 'Save preferences' }));

    // Nothing is sent without consent.
    expect(await screen.findByRole('alert')).toHaveTextContent('Tick the box to let us keep your dietary restrictions');
    expect(body).toBeUndefined();

    await user.click(screen.getByRole('checkbox', { name: /I agree that the hotel keeps my dietary restrictions/ }));
    await user.click(screen.getByRole('button', { name: 'Save preferences' }));

    expect(await screen.findByText('Your preferences are saved.')).toBeInTheDocument();
    expect(body).toEqual({
      roomType: 'Suite',
      floor: 'High',
      bedType: 'King',
      dietaryRestrictions: ['Vegetarian'],
      dietaryConsent: true,
    });
  });

  it('shows the consent message when the API refuses dietary data without consent', async () => {
    server.use(
      http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(saved)),
      http.put(`*/api/guests/${GUEST1_ID}/preferences`, () =>
        problem(400, 'validation_failed', { dietaryConsent: ['consent_required'] }),
      ),
    );
    const { user } = await openAs('guest1', `/guest/${GUEST1_ID}/preferences`);

    // The saved consent is shown ticked.
    const consent = await screen.findByRole('checkbox', { name: /I agree that the hotel keeps/ });
    expect(consent).toBeChecked();
    await user.click(screen.getByRole('button', { name: 'Save preferences' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Tick the box to let us keep your dietary restrictions');
  });

  it('shows staff the preferences read-only', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(saved)));
    await openAs('staff', `/guest/${GUEST1_ID}/preferences`);

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest preferences' })).toBeInTheDocument();
    expect(await screen.findByText('Vegetarian and Nut allergy')).toBeInTheDocument();
    expect(screen.getByText('High floor')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save preferences' })).not.toBeInTheDocument();
  });

  it('says so when the API refuses (403)', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => problem(403, 'forbidden')));
    await openAs('staff', `/guest/${GUEST1_ID}/preferences`);

    expect(
      await screen.findByRole('heading', { level: 1, name: "You can't view these preferences" }),
    ).toBeInTheDocument();
  });

  it('renders in Hebrew right to left', async () => {
    await openAs('guest1', `/guest/${GUEST1_ID}/preferences`);
    expect(await screen.findByRole('heading', { level: 1, name: 'Stay preferences' })).toBeInTheDocument();
    await act(() => setLanguage('he', { remember: false }));

    expect(await screen.findByRole('heading', { level: 1, name: 'העדפות שהייה' })).toBeInTheDocument();
    expect(document.documentElement).toHaveAttribute('dir', 'rtl');
    expect(screen.getByRole('button', { name: 'שמירת העדפות' })).toBeInTheDocument();
  });
});

describe('Guest preferences on a booking (F-70)', () => {
  it('shows staff the guest preferences, and guests do not get the card', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(saved)));
    await openAs('staff', `/booking/${BOOKING_ID}`);

    const card = await screen.findByRole('region', { name: 'Guest preferences' });
    expect(await within(card).findByText('Vegetarian and Nut allergy')).toBeInTheDocument();
    expect(within(card).getByText('King bed')).toBeInTheDocument();
  });

  it('is not shown to the guest on their own booking', async () => {
    await openAs('guest1', `/booking/${BOOKING_ID}`);

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Guest preferences' })).not.toBeInTheDocument();
  });
});

describe('Search pre-fill (F-70)', () => {
  it("fills in the guest's preferred room type when search opens without filters", async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(saved)));
    const { router } = await openAs('guest1', '/search');

    await waitFor(() => {
      expect(router.state.location.search).toBe('?roomType=Suite');
    });
  });

  it('keeps the filters of a link', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(saved)));
    const { router } = await openAs('guest1', '/search?roomType=Standard');

    expect(await screen.findByRole('heading', { level: 1, name: 'Find a room' })).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.search).toBe('?roomType=Standard');
  });

  it('leaves search alone for a guest without a preferred room type', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/preferences`, () => HttpResponse.json(emptyPreferences(GUEST1_ID))));
    const { router } = await openAs('guest1', '/search');

    expect(await screen.findByRole('heading', { level: 1, name: 'Find a room' })).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.search).toBe('');
  });
});
