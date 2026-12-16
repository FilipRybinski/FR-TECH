import { expect, test } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';

test.beforeEach(async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await mockIdentity(page);
});

test('a Polish browser opens the app in Polish, html lang included', async ({
  page,
}) => {
  await page.goto('/login');
  await expect(page.locator('html')).toHaveAttribute('lang', 'pl');
  await expect(
    page.getByRole('link', { name: 'Regulamin' }).first(),
  ).toBeVisible();
});

test.describe('an English browser', () => {
  test.use({ locale: 'en-US' });

  test('opens in English with html lang set before the app starts', async ({
    page,
  }) => {
    // The inline script in index.html runs before any app code.
    await page.addInitScript(() => {
      document.addEventListener('DOMContentLoaded', () => {
        document.documentElement.dataset['langAtStart'] =
          document.documentElement.lang;
      });
    });
    await page.goto('/login');
    await expect(page.locator('html')).toHaveAttribute('lang', 'en');
    await expect(page.locator('html')).toHaveAttribute(
      'data-lang-at-start',
      'en',
    );
    await expect(
      page.getByRole('link', { name: 'Terms' }).first(),
    ).toBeVisible();
  });

  test('a manual choice survives a reload', async ({ page }) => {
    await page.goto('/login');
    await page
      .getByRole('button', { name: /^EN\./ })
      .filter({ visible: true })
      .first()
      .click();
    await expect(page.locator('html')).toHaveAttribute('lang', 'pl');
    await page.reload();
    await expect(page.locator('html')).toHaveAttribute('lang', 'pl');
  });
});
