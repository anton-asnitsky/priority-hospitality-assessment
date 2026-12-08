import { expect, expectNoSeriousA11yViolations, randomStay, test } from './fixtures.ts';

// Journey 4 (B-11, F-60): a visitor switches to Hebrew; the page turns right to left, the search works in Hebrew,
// the choice survives a reload, and switching back restores English. The lazy Hebrew chunks load under the CSP.
test('a visitor switches to Hebrew, searches right to left and switches back', async ({ page }) => {
  const stay = randomStay(2);

  await page.goto('/search');
  await expect(page.getByRole('heading', { name: 'Find a room', level: 1 })).toBeVisible();
  await page.getByRole('button', { name: 'עברית' }).click();

  await expect(page.getByRole('heading', { name: 'חיפוש חדר', level: 1 })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
  await expect(page.locator('html')).toHaveAttribute('lang', 'he');
  // Right to left for real: the brand sits on the right of the header.
  const header = await page.locator('header').boundingBox();
  const brand = await page.getByRole('link', { name: 'המלון הגדול' }).boundingBox();
  expect(header && brand && brand.x + brand.width > header.x + header.width / 2).toBe(true);
  await expectNoSeriousA11yViolations(page);

  await page.getByLabel('צ׳ק-אין').fill(stay.checkIn);
  await page.getByLabel('צ׳ק-אאוט').fill(stay.checkOut);
  await page.getByRole('button', { name: 'חיפוש חדרים פנויים' }).click();
  await expect(page.getByRole('heading', { name: 'חדרים פנויים' })).toBeVisible();
  await expect(page.getByText(/פנויים? בGrand Hotel לשני לילות/)).toBeVisible();
  await expect(page.getByRole('button', { name: /^כניסה כדי להזמין את חדר \d+$/ }).first()).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await page.reload();
  await expect(page.getByRole('heading', { name: 'חדרים פנויים' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');

  await page.getByRole('button', { name: 'English' }).click();
  await expect(page.getByRole('heading', { name: 'Available rooms' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('dir', 'ltr');
});

test.describe('a Hebrew browser', () => {
  test.use({ locale: 'he-IL' });

  test('opens in Hebrew on the first visit', async ({ page }) => {
    await page.goto('/login');
    await expect(page.getByRole('heading', { name: 'כניסה', level: 1 })).toBeVisible();
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
    await expectNoSeriousA11yViolations(page);
  });
});
