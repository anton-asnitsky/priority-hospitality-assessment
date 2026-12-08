import { Navigate, createBrowserRouter, type RouteObject } from 'react-router';
import { RequireAuth } from '../features/auth/RequireAuth.tsx';
import { MeRedirect } from '../features/auth/MeRedirect.tsx';
import { AppLayout } from './AppLayout.tsx';
import { NotFoundPage, RouteError } from './RouteError.tsx';

/** Routes of frontend.md section 2; pages are lazy so each one is its own chunk. */
export const routes: RouteObject[] = [
  {
    element: <AppLayout />,
    errorElement: <RouteError />,
    children: [
      { index: true, element: <Navigate to="/search" replace /> },
      {
        path: 'login',
        lazy: async () => ({ Component: (await import('../features/auth/LoginPage.tsx')).LoginPage }),
      },
      {
        path: 'search',
        lazy: async () => ({ Component: (await import('../features/search/SearchPage.tsx')).SearchPage }),
      },
      {
        path: 'booking/:id',
        lazy: async () => {
          const { BookingPage } = await import('../features/booking/BookingPage.tsx');
          return {
            Component: () => (
              <RequireAuth>
                <BookingPage />
              </RequireAuth>
            ),
          };
        },
      },
      {
        path: 'guest/:id',
        lazy: async () => {
          const { GuestPage } = await import('../features/guest/GuestPage.tsx');
          return {
            Component: () => (
              <RequireAuth>
                <GuestPage />
              </RequireAuth>
            ),
          };
        },
      },
      {
        // F-70: the guest edits their own; Staff and Admins read (the API decides, ADR 0014).
        path: 'guest/:id/preferences',
        lazy: async () => {
          const { PreferencesPage } = await import('../features/preferences/PreferencesPage.tsx');
          return {
            Component: () => (
              <RequireAuth>
                <PreferencesPage />
              </RequireAuth>
            ),
          };
        },
      },
      {
        // F-71: the owner guest and staff; loyalty-api enforces who may read which member (ADR 0014).
        path: 'guest/:id/loyalty',
        lazy: async () => {
          const { LoyaltyPage } = await import('../features/loyalty/LoyaltyPage.tsx');
          return {
            Component: () => (
              <RequireAuth>
                <LoyaltyPage />
              </RequireAuth>
            ),
          };
        },
      },
      {
        // F-68: Staff/Admin dashboard; analytics-api enforces the roles and the hotel (ADR 0014).
        path: 'analytics',
        lazy: async () => {
          const { AnalyticsPage } = await import('../features/analytics/AnalyticsPage.tsx');
          return {
            Component: () => (
              <RequireAuth roles={['Staff', 'Admin']}>
                <AnalyticsPage />
              </RequireAuth>
            ),
          };
        },
      },
      {
        path: 'me',
        element: (
          <RequireAuth>
            <MeRedirect />
          </RequireAuth>
        ),
      },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
];

export function createRouter() {
  return createBrowserRouter(routes);
}
