import { readFile } from 'node:fs/promises';
import { expect, expectNoSeriousA11yViolations, GUEST_1, signIn, test } from './fixtures.ts';

// F-62 (B-17): a guest downloads their data from "My bookings". Erasure is only opened and dismissed here: the
// shared demo guests must stay usable (the API tests erase guests of their own).
test('a guest downloads their data and can back out of erasure', async ({ page }) => {
  await page.goto('/search');
  await page.getByRole('link', { name: 'Sign in' }).click();
  await signIn(page, GUEST_1);
  await page.getByRole('link', { name: 'My bookings', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Your data' })).toBeVisible();

  const downloading = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Download my data' }).click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(/^guest-export-\d{4}-\d{2}-\d{2}\.json$/);
  const exported = JSON.parse(await readFile(await download.path(), 'utf8')) as {
    schemaVersion: string;
    guest: { email: string; erasedAt: string | null };
    activity: { actorRole: string }[];
  };
  expect(exported.schemaVersion).toBe('1');
  expect(exported.guest.erasedAt).toBeNull();
  expect(exported.guest.email).toContain('@');

  await page.getByRole('button', { name: 'Erase my data' }).click();
  const dialog = page.getByRole('dialog', { name: 'Erase your personal data?' });
  await expect(dialog.getByRole('button', { name: 'Erase my data' })).toBeDisabled();
  await expectNoSeriousA11yViolations(page);
  await dialog.getByRole('button', { name: 'Keep my data' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('heading', { name: `Hello, ${GUEST_1}` })).toBeVisible();
});
