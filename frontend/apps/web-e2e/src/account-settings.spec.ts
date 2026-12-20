import { expect, test } from '@playwright/test';

import { mockIdentity, TEST_PASSWORD } from './support/identity-mock';
import { mockReauth, REAUTH_PASSWORD } from './support/reauth-mock';

test('changes and cancels a pending email address', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page);
  await page.goto('/app/settings/profile');

  await page.getByRole('button', { name: 'Zmień adres' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await dialog.getByLabel('Nowy adres e-mail').fill('nowy@example.com');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();

  await expect(
    page.getByText('Czeka na potwierdzenie: nowy@example.com'),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Anuluj zmianę' }).click();
  await expect(page.getByRole('button', { name: 'Zmień adres' })).toBeVisible();
});

test('enables two-step verification and revokes other sessions', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await page.goto('/app/settings/security');

  await page
    .getByRole('button', { name: 'Włącz weryfikację dwuetapową' })
    .click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Obecne hasło').fill(TEST_PASSWORD);
  await dialog.getByRole('button', { name: 'Dalej' }).click();
  await expect(
    dialog.getByRole('img', {
      name: 'Kod QR konfiguracji weryfikacji dwuetapowej',
    }),
  ).toBeVisible();
  await dialog.getByRole('button', { name: 'Dalej' }).click();
  await dialog.getByLabel('Kod z aplikacji').fill('123456');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('ABCD-EFGH')).toBeVisible();
  await dialog.getByRole('button', { name: 'Zapisałem kody' }).click();
  await expect(
    page.getByRole('button', { name: 'Nowe kody zapasowe' }),
  ).toBeVisible();

  await page.getByRole('button', { name: 'Nowe kody zapasowe' }).click();
  await dialog.getByLabel('Obecne hasło').fill(TEST_PASSWORD);
  await dialog.getByLabel('Kod z aplikacji lub kod zapasowy').fill('000000');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('ABCD-EFGH')).toHaveCount(0);
  await dialog.getByLabel('Kod z aplikacji lub kod zapasowy').fill('123456');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('ABCD-EFGH')).toBeVisible();
  await dialog.getByRole('button', { name: 'Zapisałem kody' }).click();

  await page.getByRole('button', { name: 'Wyloguj wszystkie inne' }).click();
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(page.getByText('Firefox')).toHaveCount(0);
  await expect(page.getByText('To urządzenie')).toBeVisible();
});

test('confirms account deletion and returns to sign in', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page);
  await page.goto('/app/settings/account');

  await page.getByRole('button', { name: 'Usuń konto' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await dialog.getByLabel('Wpisz USUŃ').fill('USUŃ');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();

  await expect(page).toHaveURL(/\/login/);
});
