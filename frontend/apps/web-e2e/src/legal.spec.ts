import { expect, type Page, test } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';

// A first visit: no cookie decision yet (the config accepts them for other specs).
test.use({ storageState: { cookies: [], origins: [] } });

test.beforeEach(async ({ page }) => {
  await mockIdentity(page);
});

const banner = (page: Page) =>
  page.getByRole('region', { name: 'Pliki cookies' });

test('cookie banner asks once and remembers "Akceptuj wszystkie"', async ({
  page,
}) => {
  await page.goto('/');
  await expect(banner(page)).toContainText('Szanujemy Twoją prywatność');
  await banner(page)
    .getByRole('button', { name: 'Akceptuj wszystkie' })
    .click();
  await expect(banner(page)).toBeHidden();
  await page.reload();
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(banner(page)).toBeHidden();
});

test('cookie settings from the footer save "functional" off', async ({
  page,
}) => {
  await page.goto('/');
  await banner(page).getByRole('button', { name: 'Tylko niezbędne' }).click();
  await expect(banner(page)).toBeHidden();
  await page.getByRole('button', { name: 'Ustawienia cookies' }).click();
  await expect(banner(page)).toContainText('Ustawienia plików cookies');
  await expect(banner(page).getByRole('switch')).toHaveAttribute(
    'aria-checked',
    'false',
  );
  await banner(page).getByRole('button', { name: 'Zapisz wybór' }).click();
  await expect(banner(page)).toBeHidden();
  const stored = await page.evaluate(() =>
    localStorage.getItem('cookie-consent'),
  );
  expect(stored).toContain('"functional":false');
});

test('footer links the terms with the privacy and cookie sections', async ({
  page,
}) => {
  await page.goto('/');
  await banner(page)
    .getByRole('button', { name: 'Akceptuj wszystkie' })
    .click();
  await page
    .getByRole('contentinfo')
    .getByRole('link', { name: 'Regulamin' })
    .click();
  await expect(page).toHaveURL(/\/terms$/);
  await expect(page).toHaveTitle('Regulamin i polityka cookies | FR-TECH');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Regulamin i polityka cookies',
  );
  await expect(page.locator('#privacy')).toContainText('RODO');
  await expect(page.locator('#cookies table')).toContainText('refresh_token');
});
