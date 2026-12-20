import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

import { mockIdentity } from './support/identity-mock';
import {
  mockReauth,
  REAUTH_CODE,
  REAUTH_PASSWORD,
} from './support/reauth-mock';

async function expectNoViolations(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .include('[role="dialog"]')
    .analyze();
  expect(result.violations).toEqual([]);
}

async function openEmailChange(page: Page) {
  await page.goto('/app/settings/profile');
  await page.getByRole('button', { name: 'Zmień adres' }).click();
  return page.getByRole('dialog');
}

test('c1/c6: asks for the password, shows the attempts left, then lets the action continue', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page);
  const dialog = await openEmailChange(page);
  await expect(dialog.getByText('Potwierdź, że to Ty')).toBeVisible();
  await expect(dialog.getByText('Zmiana adresu e-mail')).toBeVisible();
  await expectNoViolations(page);

  await dialog.getByLabel('Obecne hasło').fill('zle-haslo-1');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('Hasło jest nieprawidłowe.')).toBeVisible();
  await expect(dialog.getByText('Zostały 2 próby.')).toBeVisible();
  await expectNoViolations(page);

  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByLabel('Nowy adres e-mail')).toBeVisible();
});

test('cact: a confirmation from the last 10 minutes skips the window', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page, { confirmed: true });
  const dialog = await openEmailChange(page);
  await expect(dialog.getByLabel('Nowy adres e-mail')).toBeVisible();
  await expect(dialog.getByText('Potwierdź, że to Ty')).toHaveCount(0);
});

test('c4: a 2FA account asks for the app code after the password', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true, twoFactorEnabled: true });
  await mockReauth(page, { twoFactor: true });
  const dialog = await openEmailChange(page);
  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('Weryfikacja dwuetapowa')).toBeVisible();
  await expectNoViolations(page);

  await dialog.getByLabel('Kod z aplikacji').fill('000000');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('Ten kod nie pasuje.')).toBeVisible();

  await dialog.getByLabel('Kod z aplikacji').fill(REAUTH_CODE);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByLabel('Nowy adres e-mail')).toBeVisible();
});

test('c2/c3: an account without a password confirms with an e-mail code', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true, newAccount: true });
  await mockReauth(page, { hasPassword: false });
  await page.goto('/app/settings/account');
  await page.getByRole('button', { name: 'Usuń konto' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByText('To konto nie ma hasła.')).toBeVisible();
  await dialog.getByRole('button', { name: 'Kod na e-mail' }).click();
  await expect(dialog.getByText('Wysłaliśmy 6-cyfrowy kod na')).toBeVisible();
  await expectNoViolations(page);
  await dialog.getByLabel('Kod z e-maila').fill(REAUTH_CODE);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByLabel('Wpisz USUŃ')).toBeVisible();
});

test('c8: the lock shows a timer and nothing is changed', async ({ page }) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page, { lockSeconds: 120 });
  const dialog = await openEmailChange(page);
  await dialog.getByLabel('Obecne hasło').fill('zle-haslo-1');
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('Wstrzymaliśmy potwierdzanie.')).toBeVisible();
  await expect(dialog.getByRole('timer')).toContainText('2:0');
  await expectNoViolations(page);
});

test('c1n: a lost connection keeps the window and says nothing changed', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page);
  const dialog = await openEmailChange(page);
  await page.route('**/Identity/Reauth/Password', (route) => route.abort());
  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByText('Nie udało się połączyć.')).toBeVisible();
  await expectNoViolations(page);
});
