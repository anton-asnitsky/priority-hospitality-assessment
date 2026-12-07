import { useState } from 'react';
import { RouterProvider } from 'react-router';
import { AppProviders } from './providers/AppProviders.tsx';
import { createQueryClient } from './queryClient.ts';
import { createRouter } from './router.tsx';

/** F-20 shell: providers (i18n, AntD, TanStack Query, auth) around the data router. */
export function App() {
  const [client] = useState(createQueryClient);
  const [router] = useState(createRouter);
  return (
    <AppProviders client={client}>
      <RouterProvider router={router} />
    </AppProviders>
  );
}
