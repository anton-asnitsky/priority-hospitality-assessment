import {
  bookFirstRoom,
  expect,
  expectNoSeriousA11yViolations,
  GUEST_2,
  randomStay,
  searchRooms,
  signIn,
  test,
} from './fixtures.ts';

// Journey 3 (R-23): a guest finds a new booking under Upcoming in "My bookings", opens it from there and comes back.
test('a guest sees a new booking in their history and opens it', async ({ page }) => {
  const stay = randomStay(1);

  await page.goto('/search');
  await page.getByRole('link', { name: 'Sign in' }).click();
  await signIn(page, GUEST_2);
  await expect(page).toHaveURL(/\/search/);
  await searchRooms(page, stay.checkIn, stay.checkOut);
  const room = await bookFirstRoom(page);
  const bookingUrl = page.url();

  await page.getByRole('link', { name: 'My bookings', exact: true }).click();
  await expect(page).toHaveURL(/\/guest\/[0-9a-f-]{36}$/);
  await expect(page.getByRole('heading', { name: `Hello, ${GUEST_2}` })).toBeVisible();
  await expect(page.getByRole('tab', { name: /^Upcoming \(\d+\)$/ })).toHaveAttribute('aria-selected', 'true');
  await expectNoSeriousA11yViolations(page);

  // The list is newest check-in first and pages on demand, so open the booking through its own link if shown,
  // else through "Show more bookings".
  const link = page.locator(`a[href="${new URL(bookingUrl).pathname}"]`);
  while ((await link.count()) === 0 && (await page.getByRole('button', { name: 'Show more bookings' }).count()) > 0) {
    await page.getByRole('button', { name: 'Show more bookings' }).click();
  }
  await expect(link).toHaveAccessibleName(new RegExp(`^Room ${room} · `));
  await link.click();
  await expect(page).toHaveURL(bookingUrl);
  await expect(page.getByRole('heading', { name: `Booking for room ${room}` })).toBeVisible();

  await page.getByRole('link', { name: 'Back to my bookings' }).click();
  await expect(page.getByRole('heading', { name: `Hello, ${GUEST_2}` })).toBeVisible();
});
