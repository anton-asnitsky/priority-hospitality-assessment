import {
  bookFirstRoom,
  expect,
  expectNoSeriousA11yViolations,
  GUEST_1,
  randomStay,
  searchRooms,
  signIn,
  test,
} from './fixtures.ts';

// F-67 (B-14): the installable PWA against the real nginx image. A guest's booking stays readable offline, even after
// a reload (which ends the in-memory session), read-only; sign-out deletes it from the device.
test('a guest still sees a booking offline, read-only, until signing out', async ({ page, context }) => {
  const stay = randomStay(2);

  // Installable: the manifest is linked and served, the worker is revalidated on every request.
  const manifest = await page.request.get('/manifest.webmanifest');
  expect(manifest.ok()).toBe(true);
  expect(await manifest.json()).toMatchObject({ name: 'Grand Hotel', start_url: '/search', display: 'standalone' });
  const worker = await page.request.get('/sw.js');
  expect(worker.headers()['cache-control']).toBe('no-cache');
  expect(worker.headers()['content-security-policy']).toContain("worker-src 'self'");

  const tokens: string[] = [];
  page.on('response', (response) => {
    if (response.url().endsWith('/api/auth/token') && response.ok()) {
      void response.json().then((body: { accessToken: string }) => tokens.push(body.accessToken));
    }
  });

  await page.goto('/login');
  await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', '/manifest.webmanifest');
  await signIn(page, GUEST_1);
  await expect(page).toHaveURL(/\/search/);
  await searchRooms(page, stay.checkIn, stay.checkOut);
  const room = await bookFirstRoom(page);
  const bookingUrl = page.url();

  // The service worker is active (it saved the shell while installing).
  await page.evaluate(async () => {
    await navigator.serviceWorker.ready;
  });

  // The booking is saved on the device, the token is not (T-28, ASVS V3/V14).
  const stored = await page.evaluate(async () => {
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open('grand-hotel-offline');
      request.onsuccess = () => {
        resolve(request.result);
      };
      request.onerror = () => {
        reject(new Error('open failed'));
      };
    });
    const record = await new Promise<unknown>((resolve) => {
      const request = db.transaction('snapshot').objectStore('snapshot').get('current');
      request.onsuccess = () => {
        resolve(request.result);
      };
    });
    db.close();
    return JSON.stringify({ record, local: Object.entries(localStorage), session: Object.entries(sessionStorage) });
  });
  expect(stored).toContain(bookingUrl.split('/').at(-1));
  expect(tokens.length).toBeGreaterThan(0);
  for (const token of tokens) expect(stored).not.toContain(token);

  // Offline, the open page stays read-only.
  await context.setOffline(true);
  await expect(page.getByText("You're offline", { exact: true })).toBeVisible();
  await expect(
    page.getByText("You're offline. Editing and cancelling are unavailable until you reconnect."),
  ).toBeVisible();
  await expect(page.getByRole('region', { name: 'Edit dates' })).toHaveCount(0);

  // A reload offline: the shell comes from the worker, the booking from IndexedDB, without a session.
  await page.reload();
  await expect(page.getByRole('heading', { name: `Booking for room ${room}` })).toBeVisible();
  await expect(
    page.getByText(new RegExp(`^Showing the bookings saved on this device for ${GUEST_1}\\.`)),
  ).toBeVisible();
  await expect(page.getByText(/^Saved on this device /)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Cancel booking' })).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);

  // Back online, the session is gone (in memory only): sign in again, then sign out.
  await context.setOffline(false);
  await expect(page).toHaveURL(/\/login\?returnTo=/);
  await signIn(page, GUEST_1);
  await expect(page).toHaveURL(bookingUrl);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page).toHaveURL(/\/search/);

  // Sign-out deleted the saved booking: offline, nothing is shown without a session.
  await context.setOffline(true);
  await page.goto(bookingUrl);
  await expect(page).toHaveURL(/\/login\?returnTo=/);
  await expect(page.getByText("Signing in needs a connection. Try again when you're back online.")).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeDisabled();
  await context.setOffline(false);
});
