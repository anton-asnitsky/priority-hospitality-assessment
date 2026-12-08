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

// F-66 (B-13): the booking page follows a change made elsewhere without a reload. The guest books in the browser,
// then the same booking is cancelled through the API (another device); the open page turns read-only by itself.
test('the booking page updates live when the booking is cancelled elsewhere', async ({ page, request }) => {
  const stay = randomStay(1);

  await page.goto('/login');
  // The sign-in budget is 5 a minute per address (ADR 0016) and the suite runs in under one, so the "other device"
  // below reuses this sign-in's token instead of signing in again.
  const tokenResponse = page.waitForResponse(
    (response) => response.url().endsWith('/api/auth/token') && response.status() === 200,
  );
  await signIn(page, GUEST_1);
  const { accessToken } = (await (await tokenResponse).json()) as { accessToken: string };
  await expect(page).toHaveURL(/\/search/);
  await searchRooms(page, stay.checkIn, stay.checkOut);
  await bookFirstRoom(page);
  await expect(page.getByText('Live updates on')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Cancel booking' })).toBeVisible();
  const id = new URL(page.url()).pathname.split('/').at(-1) ?? '';
  // A marker that a reload would wipe.
  await page.evaluate(() => {
    (window as Window & { __sameDocument?: boolean }).__sameDocument = true;
  });

  // "Another device" of the same guest cancels through the API.
  const cancelled = await request.delete(`/api/bookings/${id}`, {
    headers: { Authorization: `Bearer ${accessToken}` },
  });
  expect(cancelled.status()).toBe(204);

  await expect(page.getByText('This booking was cancelled elsewhere. It can no longer be changed.')).toBeVisible();
  await expect(page.getByText('Cancelled', { exact: true })).toBeVisible();
  await expect(page.getByText('This booking is cancelled and can no longer be changed.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Cancel booking' })).toHaveCount(0);
  expect(
    await page.evaluate(() => (window as Window & { __sameDocument?: boolean }).__sameDocument),
    'the page was not reloaded',
  ).toBe(true);
  await expectNoSeriousA11yViolations(page);
});
