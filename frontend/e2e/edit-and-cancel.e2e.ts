import {
  bookFirstRoom,
  expect,
  expectNoSeriousA11yViolations,
  GUEST_1,
  hotelDate,
  randomStay,
  searchRooms,
  signIn,
  test,
} from './fixtures.ts';

// Journey 2 (R-22): a guest changes the dates of a booking (the total follows) and then cancels it; a cancelled
// booking is read-only.
test('a guest changes the dates of a booking and cancels it', async ({ page }) => {
  const stay = randomStay(2);

  await page.goto('/login');
  await signIn(page, GUEST_1);
  await expect(page).toHaveURL(/\/search/);
  await searchRooms(page, stay.checkIn, stay.checkOut);
  await bookFirstRoom(page);
  await expect(page.getByText('2 nights')).toBeVisible();

  // Edit: one more night, same room.
  const edit = page.getByRole('region', { name: 'Edit dates' });
  await edit.getByLabel('Check-in').fill(stay.checkIn);
  await edit.getByLabel('Check-out').fill(hotelDate(stay.offset + 3));
  await edit.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Booking updated.')).toBeVisible();
  await expect(page.getByText('3 nights')).toBeVisible();

  // Cancel with confirmation.
  await page.getByRole('button', { name: 'Cancel booking' }).click();
  const dialog = page.getByRole('dialog', { name: 'Cancel this booking?' });
  await expect(dialog).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await dialog.getByRole('button', { name: 'Yes, cancel booking' }).click();

  await expect(page.getByText('Booking cancelled.')).toBeVisible();
  await expect(page.getByText('Cancelled', { exact: true })).toBeVisible();
  await expect(page.getByText('This booking is cancelled and can no longer be changed.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Save changes' })).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);
});
