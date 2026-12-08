import { screen, waitFor, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { GuestExport } from '../../api/generated/model/index.ts';
import { renderApp, signIn } from '../../test/render.tsx';
import { GUEST1_ID, server } from '../../test/server.ts';

const exportBody: GuestExport = {
  schemaVersion: '1',
  exportedAt: '2027-01-02T09:15:22Z',
  guest: {
    id: GUEST1_ID,
    firstName: 'Avery',
    lastName: 'Guest',
    email: 'guest1@grandhotel.example',
    phone: '+1',
    erasedAt: null,
  },
  bookings: [],
  preferences: null,
  loyalty: null,
  activity: [],
};

async function openAs(username: string) {
  const view = renderApp(`/login?returnTo=${encodeURIComponent(`/guest/${GUEST1_ID}`)}`);
  await signIn(view.user, username);
  return view;
}

function problem(status: number, code: string) {
  return HttpResponse.json({ status, code }, { status, headers: { 'Content-Type': 'application/problem+json' } });
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('Your data (F-62)', () => {
  it('downloads the export as a dated JSON file', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/export`, () => HttpResponse.json(exportBody)));
    const createUrl = vi.fn(() => 'blob:export');
    const revokeUrl = vi.fn();
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: createUrl, revokeObjectURL: revokeUrl }));
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const { user } = await openAs('guest1');

    await user.click(await screen.findByText('Download my data'));

    await waitFor(() => {
      expect(click).toHaveBeenCalledOnce();
    });
    const link = click.mock.contexts[0] as HTMLAnchorElement;
    expect(link.download).toBe('guest-export-2027-01-02.json');
    expect(link.href).toBe('blob:export');
    expect(revokeUrl).toHaveBeenCalledWith('blob:export');
  });

  it('explains the hourly limit when downloads are rate limited', async () => {
    server.use(http.get(`*/api/guests/${GUEST1_ID}/export`, () => problem(429, 'rate_limited')));
    const { user } = await openAs('guest1');

    await user.click(await screen.findByText('Download my data'));

    expect(
      await screen.findByText('You can download your data 3 times an hour. Please try again later.'),
    ).toBeInTheDocument();
  });

  it('erases only after ERASE is typed, then signs out and says so', async () => {
    let body: unknown;
    server.use(
      http.delete(`*/api/guests/${GUEST1_ID}`, async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user, router } = await openAs('guest1');

    await user.click(await screen.findByText('Erase my data'));
    const dialog = await screen.findByRole('dialog', { name: 'Erase your personal data?' });
    const confirm = within(dialog).getByText('Erase my data').closest('button');
    expect(confirm).toBeDisabled();
    await user.type(within(dialog).getByLabelText('Type ERASE to confirm'), 'ERASE');
    expect(confirm).toBeEnabled();
    await user.click(within(dialog).getByText('Erase my data'));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/search');
    });
    expect(body).toEqual({ confirm: 'ERASE' });
    expect(
      await screen.findByText('Your personal data has been erased and you have been signed out.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Sign in' })).toBeInTheDocument();
  });

  it('asks to cancel current bookings first when the API answers 409', async () => {
    server.use(http.delete(`*/api/guests/${GUEST1_ID}`, () => problem(409, 'guest_has_active_bookings')));
    const { user } = await openAs('guest1');

    await user.click(await screen.findByText('Erase my data'));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Type ERASE to confirm'), 'ERASE');
    await user.click(within(dialog).getByText('Erase my data'));

    expect(
      await screen.findByText('Cancel your current and upcoming bookings first, then erase your data.'),
    ).toBeInTheDocument();
  });

  it('is not shown to staff', async () => {
    await openAs('staff');

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest bookings' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Your data' })).not.toBeInTheDocument();
  });
});
