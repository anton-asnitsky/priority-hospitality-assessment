import AxeBuilder from '@axe-core/playwright';
import { expect, test as base, type Page } from '@playwright/test';

/** Demo guests (A-05): the password is the user name followed by "-demo". */
export const GUEST_1 = 'guest1';
export const GUEST_2 = 'guest2';

declare global {
  interface Window {
    __cspViolations?: string[];
  }
}

/**
 * Every journey also checks the cross-cutting guarantees of the frontend (ADR 0009, ADR 0016, D-14): the CSP header
 * is served without `'unsafe-inline'`, no `securitypolicyviolation` fires, and every `<style>` element AntD injects
 * at runtime carries the per-response nonce from that header.
 */
export const test = base.extend<{ cspGuard: undefined }>({
  cspGuard: [
    async ({ page }, use) => {
      await page.addInitScript(() => {
        window.__cspViolations = [];
        document.addEventListener('securitypolicyviolation', (event) => {
          window.__cspViolations?.push(`${event.violatedDirective}: ${event.blockedURI}`);
        });
      });
      const csp: string[] = [];
      page.on('response', (response) => {
        if (response.request().resourceType() === 'document') {
          csp.push(response.headers()['content-security-policy'] ?? '');
        }
      });

      await use(undefined);

      expect(csp.length, 'at least one document was loaded').toBeGreaterThan(0);
      for (const header of csp) {
        expect(header).toMatch(/(^|; )script-src 'self';/);
        expect(header).toMatch(/(^|; )style-src 'self' 'nonce-[0-9a-f]{32}';/);
        expect(header).not.toContain('unsafe-inline');
      }
      expect(await page.evaluate(() => window.__cspViolations ?? [])).toEqual([]);

      // The policy really blocks: a nonce-less <style> is refused and reported.
      const probe = await page.evaluate(async () => {
        const style = document.createElement('style');
        style.textContent = 'body { outline: 9px solid rgb(255, 0, 0) }';
        document.head.append(style);
        await new Promise((resolve) => setTimeout(resolve, 100));
        const outline = getComputedStyle(document.body).outlineColor;
        style.remove();
        const reported = (window.__cspViolations ?? []).some((v) => v.startsWith('style-src-elem'));
        window.__cspViolations = [];
        return { outline, reported };
      });
      expect(probe.reported, 'a nonce-less <style> is reported').toBe(true);
      expect(probe.outline).not.toBe('rgb(255, 0, 0)');
      const nonce = /'nonce-([^']+)'/.exec(csp.at(-1) ?? '')?.[1];
      expect(nonce, 'the HTML response carries a style nonce').toBeTruthy();
      const styleNonces = await page.evaluate(() =>
        [...document.querySelectorAll('style')].map((style) => style.nonce),
      );
      for (const styleNonce of styleNonces) expect(styleNonce, 'runtime <style> without the nonce').toBe(nonce);
    },
    { auto: true },
  ],
});

export { expect };

/** The hotel's "today" (Asia/Jerusalem unless the page says otherwise) plus `days`, as YYYY-MM-DD. */
export function hotelDate(days: number, timeZone = 'Asia/Jerusalem'): string {
  const today = new Intl.DateTimeFormat('en-CA', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date());
  const date = new Date(`${today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/**
 * A stay far enough ahead that repeated runs against the same stack rarely meet their own earlier bookings:
 * a random check-in 60 to 480 days ahead (bookings open 18 months ahead).
 */
export function randomStay(nights: number): { checkIn: string; checkOut: string; offset: number } {
  const offset = 60 + Math.floor(Math.random() * 420);
  return { checkIn: hotelDate(offset), checkOut: hotelDate(offset + nights), offset };
}

/**
 * Signs in through the form. Sign-in is limited to 5 per minute per address (ADR 0016), and the suite signs in more
 * often than that, so a 429 waits for its `Retry-After` and submits again (the wait is added to the test's timeout).
 */
export async function signIn(page: Page, username: string): Promise<void> {
  await page.getByLabel('User name').fill(username);
  await page.getByLabel('Password').fill(`${username}-demo`);
  for (let attempt = 1; ; attempt++) {
    const responded = page.waitForResponse(
      (response) => response.url().endsWith('/api/auth/token') && response.request().method() === 'POST',
    );
    await page.getByRole('button', { name: 'Sign in' }).click();
    const response = await responded;
    if (response.status() !== 429 || attempt === 3) return;
    const waitMs = (Number(response.headers()['retry-after'] ?? '60') + 1) * 1000;
    test.info().setTimeout(test.info().timeout + waitMs);
    await page.waitForTimeout(waitMs);
  }
}

export async function searchRooms(page: Page, checkIn: string, checkOut: string): Promise<void> {
  await page.getByLabel('Check-in').fill(checkIn);
  await page.getByLabel('Check-out').fill(checkOut);
  await page.getByRole('button', { name: 'Search availability' }).click();
  await expect(page.getByRole('heading', { name: 'Available rooms' })).toBeVisible();
}

/** Books the first room offered and returns its number; expects the booking page to open. */
export async function bookFirstRoom(page: Page): Promise<string> {
  const button = page.getByRole('button', { name: /^Book room \d+$/ }).first();
  const label = (await button.getAttribute('aria-label')) ?? '';
  const room = /(\d+)$/.exec(label)?.[1] ?? '';
  expect(room).not.toBe('');
  await button.click();
  await expect(page.getByRole('heading', { name: `Booking for room ${room}` })).toBeVisible();
  return room;
}

/** axe-core WCAG 2.x A/AA scan of the current page; serious and critical violations fail the journey. */
export async function expectNoSeriousA11yViolations(page: Page): Promise<void> {
  // Measure the settled page: no hover state from the last click, no running transition (loading buttons fade).
  await page.mouse.move(0, 0);
  await page.waitForFunction(() => document.getAnimations().every((animation) => animation.playState !== 'running'));
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  const serious = results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical');
  expect(
    serious.map((v) => `${v.id}: ${v.help} (${v.nodes.map((n) => n.target.join(' ')).join(', ')})`),
    'serious or critical accessibility violations',
  ).toEqual([]);
}
