import { useQuery } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { apiFetch } from '../api/http.ts';
import { getAccessToken, notifyUnauthorized } from '../api/session.ts';
import { GUEST1_ID, server } from '../test/server.ts';
import { renderApp } from '../test/render.tsx';
import { AppProviders } from './providers/AppProviders.tsx';
import { createQueryClient } from './queryClient.ts';
import { routes } from './router.tsx';

async function signIn(user: ReturnType<typeof renderApp>['user'], username: string, password = `${username}-demo`) {
  await user.type(await screen.findByLabelText('User name'), username);
  await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('routing and session', () => {
  it('redirects / to the search page', async () => {
    renderApp('/');

    expect(await screen.findByRole('heading', { level: 1, name: 'Find a room' })).toBeInTheDocument();
  });

  it('shows the not-found page for unknown paths', async () => {
    renderApp('/nowhere');

    expect(await screen.findByText('Page not found')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Go to search' })).toHaveAttribute('href', '/search');
  });

  it('sends signed-out visitors of a protected page to login and back after signing in', async () => {
    const { router, user } = renderApp('/booking/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d');

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.search).toBe(
      `?returnTo=${encodeURIComponent('/booking/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d')}`,
    );

    await signIn(user, 'guest1');

    expect(await screen.findByRole('heading', { level: 1, name: 'Booking' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/booking/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d');
    expect(screen.getByText('Signed in as guest1')).toBeInTheDocument();
  });

  it('ignores an off-site returnTo', async () => {
    const { router, user } = renderApp('/login?returnTo=//evil.example');

    await signIn(user, 'staff');

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/search');
    });
  });

  it('validates the login form and shows a wrong password as an error', async () => {
    const { user } = renderApp('/login');

    await user.click(await screen.findByRole('button', { name: 'Sign in' }));
    expect(await screen.findByText('Enter your user name.')).toBeInTheDocument();
    expect(screen.getByLabelText('User name')).toHaveAttribute('aria-invalid', 'true');

    await signIn(user, 'guest1', 'wrong');
    expect(await screen.findByText('The user name or password is wrong.')).toBeInTheDocument();
  });

  it('takes a guest from /me to their dashboard and signs out', async () => {
    const { router, user } = renderApp('/login?returnTo=/me');

    await signIn(user, 'guest1');

    expect(await screen.findByRole('heading', { level: 1, name: 'Guest bookings' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/guest/${GUEST1_ID}`);

    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    expect(await screen.findByRole('link', { name: 'Sign in' })).toBeInTheDocument();
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/search');
    });
  });

  it('declares the routes of the architecture document', () => {
    const paths = routes[0]?.children?.map((route) => route.path ?? '(index)');
    expect(paths).toEqual(['(index)', 'login', 'search', 'booking/:id', 'guest/:id', 'me', '*']);
  });
});

function Probe({ url }: { readonly url: string }) {
  const query = useQuery({ queryKey: ['probe', url], queryFn: ({ signal }) => apiFetch(url, { signal }) });
  return <p>{query.status}</p>;
}

function renderProbe(url: string) {
  const client = createQueryClient();
  client.setDefaultOptions({ queries: { retry: false } });
  render(
    <AppProviders client={client}>
      <Probe url={url} />
    </AppProviders>,
  );
}

describe('global error handling', () => {
  it('shows a toast with a support reference when the server cannot be reached', async () => {
    server.use(http.get('*/api/probe', () => HttpResponse.error()));

    renderProbe('/api/probe');

    expect(
      await screen.findByText('Cannot reach the server. Check your connection and try again.'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Support reference: [0-9a-f-]{36}/)).toBeInTheDocument();
  });

  it('leaves 4xx answers to the page that asked', async () => {
    server.use(http.get('*/api/probe', () => HttpResponse.json({ code: 'booking_not_found' }, { status: 404 })));

    renderProbe('/api/probe');

    expect(await screen.findByText('error')).toBeInTheDocument();
    expect(screen.queryByText('Booking not found.')).not.toBeInTheDocument();
  });

  it('ends the session when the API rejects the token and asks to sign in again', async () => {
    const { router, user } = renderApp('/login?returnTo=/booking/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d');
    await signIn(user, 'guest1');
    await screen.findByRole('heading', { level: 1, name: 'Booking' });

    act(() => {
      notifyUnauthorized();
    });

    expect(await screen.findByText('Your session ended. Sign in again to continue.')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(getAccessToken()).toBeNull();
  });
});
