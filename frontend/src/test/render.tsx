import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { RouterProvider, createMemoryRouter } from 'react-router';
import { AppProviders } from '../app/providers/AppProviders.tsx';
import { createQueryClient } from '../app/queryClient.ts';
import { routes } from '../app/router.tsx';
import type { OfflineStore } from '../pwa/offlineStore.ts';

/** The real providers and routes on a memory router, starting at `path`. */
export function renderApp(path: string, { offlineStore }: { readonly offlineStore?: OfflineStore } = {}) {
  const client = createQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const user = userEvent.setup();
  const view = render(
    <AppProviders client={client} {...(offlineStore ? { offlineStore } : {})}>
      <RouterProvider router={router} />
    </AppProviders>,
  );
  return { ...view, router, client, user };
}

/** Signs in on the login page with a demo account (the password is `<user>-demo`). */
export async function signIn(
  user: ReturnType<typeof renderApp>['user'],
  username: string,
  password = `${username}-demo`,
) {
  await user.type(await screen.findByLabelText('User name'), username);
  await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}
