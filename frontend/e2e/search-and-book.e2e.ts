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

// Journey 1 (R-20, R-21): a signed-out visitor searches, is sent to sign in by Book, comes back to the same
// results and books; the new booking opens on its own page.
test('a visitor searches, signs in from Book and books a room', async ({ page }) => {
  const stay = randomStay(2);

  await page.goto('/search');
  await expect(page.getByRole('heading', { name: 'Find a room', level: 1 })).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await searchRooms(page, stay.checkIn, stay.checkOut);
  await expect(page.getByText(/rooms? available at Grand Hotel for 2 nights/)).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await page
    .getByRole('button', { name: /^Sign in to book room \d+$/ })
    .first()
    .click();
  await expect(page).toHaveURL(/\/login\?returnTo=/);
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await signIn(page, GUEST_1);

  // Back on the same search, now with Book buttons.
  await expect(page).toHaveURL(new RegExp(`/search\\?.*${stay.checkIn}`));
  const room = await bookFirstRoom(page);

  await expect(page).toHaveURL(/\/booking\/[0-9a-f-]{36}$/);
  await expect(page.getByText('Confirmed', { exact: true })).toBeVisible();
  await expect(page.getByText('2 nights')).toBeVisible();
  await expect(page.getByText(`Room ${room}`).first()).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});
