import { expect, expectNoSeriousA11yViolations, hotelDate, signIn, test } from './fixtures.ts';

// F-68 (B-15): the Staff/Admin dashboard. analytics-api runs in full mode only (behind the gateway), so this journey
// runs when E2E_FULL_MODE is set (CI: after the full-mode smoke tests, against http://localhost:8080). It uses the
// figures analytics-smoke.sh and the earlier journeys left behind, so it checks the page, not exact numbers.
test.skip(!process.env.E2E_FULL_MODE, 'analytics-api runs in full mode only (E2E_FULL_MODE=1, E2E_BASE_URL=gateway)');

test('staff open the analytics dashboard, change the range and read the tables', async ({ page }) => {
  await page.goto('/login?returnTo=%2Fanalytics');
  await signIn(page, 'staff');

  await expect(page).toHaveURL(/\/analytics$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Analytics' })).toBeVisible();
  await expect(page.getByRole('img', { name: /^Occupancy per night, average \d+(\.\d)?%$/ })).toBeVisible();
  await expect(
    page.getByRole('img', { name: /^Bookings and cancellations per day: \d+ made, \d+ cancelled$/ }),
  ).toBeVisible();
  await expect(page.getByRole('img', { name: 'Revenue by room type' })).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  const from = hotelDate(60);
  const to = hotelDate(89);
  await page.getByLabel('From').fill(from);
  await page.getByLabel('To').fill(to);
  await page.getByRole('button', { name: 'Show' }).click();
  await expect(page).toHaveURL(new RegExp(`/analytics\\?from=${from}&to=${to}$`));

  await page.locator('summary', { hasText: 'Occupancy table' }).click();
  const table = page.getByRole('table', { name: 'Occupancy table' });
  await expect(table.getByRole('row')).toHaveCount(31);
  // Every night shows the Grand Hotel's 12 sellable rooms (inventory read from booking-api).
  await expect(table.getByRole('cell', { name: '12', exact: true })).toHaveCount(30);

  await page.locator('summary', { hasText: 'Revenue table' }).click();
  await expect(page.getByRole('table', { name: 'Revenue table' }).getByRole('rowheader')).toHaveText([
    'Standard',
    'Deluxe',
    'Suite',
  ]);
});

test('guests get no analytics link and are sent back to search', async ({ page }) => {
  await page.goto('/login?returnTo=%2Fanalytics');
  await signIn(page, 'guest1');

  await expect(page).toHaveURL(/\/search/);
  await expect(page.getByRole('link', { name: 'Analytics' })).toHaveCount(0);
});
