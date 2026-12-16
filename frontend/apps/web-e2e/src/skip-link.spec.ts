import { expect, test, type Page } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';
import { GUEST_CODE, mockPhotoDrop } from './support/photo-drop-mock';

/** Tab to the first element, Enter: the focus must be inside <main>, and the page has one <main>. */
async function skipsToContent(page: Page): Promise<void> {
  await expect(page.locator('main#main')).toBeVisible();
  await page.keyboard.press('Tab');
  const link = page.getByTestId('skip-link');
  await expect(link).toBeFocused();
  await expect(link).toHaveText('Przejdź do treści');
  await page.keyboard.press('Enter');
  await expect(page.locator('main#main')).toBeFocused();
  await expect(page.locator('main')).toHaveCount(1);
}

test.beforeEach(async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
});

for (const path of [
  '/',
  '/terms',
  '/cv',
  '/login',
  '/forgot-password',
  '/nie-ma',
]) {
  test(`skip link moves the focus into the content on ${path}`, async ({
    page,
  }) => {
    await mockIdentity(page);
    await page.goto(path);
    await skipsToContent(page);
  });
}

test('skip link works on the panel and the guest page', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page);
  await page.goto('/app/dashboard');
  await skipsToContent(page);
  await page.goto('/app/nie-ma');
  await skipsToContent(page);
});

test('the guest page has the skip link and one <main>', async ({ page }) => {
  await mockIdentity(page);
  await mockPhotoDrop(page);
  await page.goto(`/e/${GUEST_CODE}`);
  await skipsToContent(page);
});

test('there is still one <main> while a dialog is open', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/settings/security');
  await page
    .getByRole('button', { name: 'Włącz weryfikację dwuetapową' })
    .click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.locator('main')).toHaveCount(1);
});

test('legal links sit under the sign-in screens and in the panel menu', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login');
  await expect(page.getByTestId('auth-terms')).toHaveAttribute(
    'href',
    '/terms',
  );
  await expect(page.getByTestId('auth-privacy')).toHaveAttribute(
    'href',
    '/terms#privacy',
  );
});

test('cookie settings can be changed from the panel menu', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockPhotoDrop(page);
  await page.goto('/app/dashboard');
  await page
    .getByRole('button', { name: 'Ustawienia', exact: true })
    .filter({ visible: true })
    .click();
  await expect(
    page.getByTestId('gear-terms').filter({ visible: true }),
  ).toHaveAttribute('href', '/terms');
  await page.getByTestId('gear-cookies').filter({ visible: true }).click();
  await expect(
    page.getByRole('dialog').or(page.getByRole('region', { name: /cookie/i })),
  ).toBeVisible();
});
