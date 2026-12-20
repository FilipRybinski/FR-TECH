import { expect, test } from '@playwright/test';

import { mockIdentity, USER_NOTIFICATION } from './support/identity-mock';

test('a guest has no bell and opens no notification stream', async ({
  page,
}) => {
  const hubRequests: string[] = [];
  page.on('request', (request) => {
    if (request.url().includes('/Notification/hub')) {
      hubRequests.push(request.url());
    }
  });
  await mockIdentity(page);
  await page.goto('/login');
  await expect(page.locator('form').first()).toBeVisible();
  await expect(
    page.getByRole('button', { name: /^Powiadomienia/ }),
  ).toHaveCount(0);
  expect(hubRequests).toEqual([]);
});

test(
  'a user reads a message from the administrator; the gear opens the preferences',
  { tag: '@desktop' },
  async ({ page }) => {
    await mockIdentity(page, { signedIn: true });
    await page.goto('/app/dashboard');
    const bell = page
      .getByRole('button', { name: /^Powiadomienia/ })
      .filter({ visible: true });
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 2');
    await bell.click();
    const panel = page.getByRole('dialog', { name: 'Powiadomienia' });
    await panel.getByRole('tab', { name: 'Od administratora' }).click();
    await panel.getByText(USER_NOTIFICATION.title).click();
    await expect(bell).toHaveAccessibleName('Powiadomienia, nowe: 1');

    await page
      .getByRole('button', { name: 'Ustawienia', exact: true })
      .filter({ visible: true })
      .click();
    await expect(panel).toBeHidden();
    await page.getByRole('menuitem', { name: /Preferencje/ }).click();
    await expect(page).toHaveURL(/\/app\/preferences$/);
    await expect(page).toHaveTitle('Preferencje | FR-TECH');
  },
);

test('preferences are saved; a failed save is rolled back', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true, updatePreferencesStatus: 500 });
  await page.goto('/app/preferences');
  const email = page.getByRole('switch', { name: /Powiadomienia e-mail/ });
  await expect(email).toHaveAttribute('aria-checked', 'true');
  await email.click();
  await expect(page.getByRole('alert')).toContainText('Nie udało się zapisać');
  await expect(email).toHaveAttribute('aria-checked', 'true');
});

test('a saved change is confirmed', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/preferences');
  await page.getByRole('radio', { name: /Jasny/ }).click();
  await expect(page.locator('html')).not.toHaveClass(/dark/);
  await expect(
    page.getByRole('status').filter({ hasText: 'Zapisano zmiany' }),
  ).toBeVisible();
});
