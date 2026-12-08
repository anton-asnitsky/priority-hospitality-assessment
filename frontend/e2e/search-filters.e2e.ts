import { expect, expectNoSeriousA11yViolations, randomStay, searchRooms, test } from './fixtures.ts';

// Journey 5 (B-12, F-61): a visitor narrows the free rooms by type and nightly price; the filters live in the URL,
// reach the API, survive a reload, and can be cleared.
test('a visitor filters the free rooms by type and price', async ({ page }) => {
  const stay = randomStay(2);

  await page.goto('/search');
  await searchRooms(page, stay.checkIn, stay.checkOut);
  const filters = page.getByRole('form', { name: 'Filter rooms' });
  await expect(filters).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await filters.getByRole('checkbox', { name: 'Suite' }).check();
  const filtered = page.waitForResponse(
    (response) => response.url().includes('/api/rooms/availability') && response.url().includes('roomType=Suite'),
  );
  await filters.getByRole('button', { name: 'Apply filters' }).click();
  expect((await filtered).status()).toBe(200);
  await expect(page).toHaveURL(/roomType=Suite/);

  const types = page.locator('ul li').getByText(/^(Standard|Deluxe|Suite)$/);
  await expect(types.first()).toHaveText('Suite');
  for (const text of await types.allTextContents()) expect(text).toBe('Suite');

  // A ceiling below every rate empties the list, and the empty state offers to clear.
  await filters.getByLabel(/^Highest price per night/).fill('1');
  await filters.getByRole('button', { name: 'Apply filters' }).click();
  await expect(page.getByText('No rooms match these filters')).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await page.reload();
  await expect(page.getByText('No rooms match these filters')).toBeVisible();
  await expect(page.getByRole('checkbox', { name: 'Suite' })).toBeChecked();

  await page.locator('.ant-empty').getByRole('button', { name: 'Clear filters' }).click();
  await expect(page).not.toHaveURL(/roomType|maxPrice/);
  await expect(page.getByText(/rooms? available at Grand Hotel for 2 nights/)).toBeVisible();
});
