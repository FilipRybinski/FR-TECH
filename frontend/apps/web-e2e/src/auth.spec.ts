import { expect, test } from '@playwright/test';

import {
  LOCKED_EMAIL,
  mockIdentity,
  SIGN_IN_CODE,
  TEST_PASSWORD,
  TEST_USER,
} from './support/identity-mock';

test('signs in and opens the dashboard', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page).toHaveURL(/\/app\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Dzień dobry',
  );
});

test('signs in with a code from e-mail in two steps', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('button', { name: 'Kod z e-maila' }).click();
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij kod', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Wpisz kod' })).toBeVisible();
  await expect(page.getByText('Jeśli konto istnieje')).toContainText(
    TEST_USER.email,
  );
  await expect(page.getByText(/Ponowna wysyłka za 00:\d\d/)).toBeVisible();
  await page.getByLabel('Kod z e-maila').fill(SIGN_IN_CODE);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page).toHaveURL(/\/app\/dashboard$/);
});

test('a wrong or expired e-mail code shows one error', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('button', { name: 'Kod z e-maila' }).click();
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij kod', exact: true }).click();
  await page.getByLabel('Kod z e-maila').fill('000000');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText(
    'Kod jest błędny lub wygasł',
  );
  await expect(page.getByLabel('Kod z e-maila')).toHaveAttribute(
    'aria-invalid',
    'true',
  );
  await expect(page).toHaveURL(/\/login$/);
});

test('too many code requests show a countdown on the first step', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('button', { name: 'Kod z e-maila' }).click();
  await page.getByLabel('E-mail').fill(LOCKED_EMAIL);
  await page.getByRole('button', { name: 'Wyślij kod', exact: true }).click();
  // The limit is announced once through the polite status region; the counter text itself is not a live region.
  await expect(page.getByRole('status').first()).toContainText(
    'Limit osiągnięty',
  );
  await expect(
    page.getByText(/Za dużo prób\. Spróbuj ponownie za/),
  ).toBeVisible();
  await expect(page.getByLabel('E-mail')).toBeFocused();
  await expect(
    page.getByRole('button', { name: /Wyślij kod · / }),
  ).toBeDisabled();
});

test('"Zapamiętaj mnie" is sent with the sign-in', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  const remember = page.getByLabel('Zapamiętaj mnie');
  await expect(remember).toHaveCSS('width', '16px');
  await expect(remember).toHaveCSS('height', '16px');
  await remember.check();
  const request = page.waitForRequest('**/Identity/SignIn');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  expect((await request).postDataJSON()).toMatchObject({ rememberMe: true });
  await expect(page).toHaveURL(/\/app\/dashboard$/);
});

test('too many failed attempts lock the sign-in with a countdown', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(LOCKED_EMAIL);
  await page.getByLabel('Hasło', { exact: true }).fill('zlehaslo');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText(
    'Zbyt wiele nieudanych prób logowania',
  );
  await expect(
    page.getByRole('button', { name: 'Zaloguj się', exact: true }),
  ).toBeDisabled();
  await expect(page).toHaveURL(/\/login$/);
});

test('shows an error for a wrong password', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill('zlehaslo');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page.getByRole('alert')).toHaveText(
    'Nieprawidłowy e-mail lub hasło.',
  );
  await expect(page).toHaveURL(/\/login$/);
});

test('a guest is sent to the login page and back after signing in', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/app/preferences');
  await expect(page).toHaveURL(/\/login\?returnUrl=%2Fapp%2Fpreferences$/);
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page).toHaveURL(/\/app\/preferences$/);
});

test('tabs switch between login and registration', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('tab', { name: 'Rejestracja' }).click();
  await expect(page).toHaveURL(/\/register$/);
  await expect(page).toHaveTitle('Rejestracja | FR-TECH');
  await expect(
    page.getByRole('heading', { name: 'Utwórz konto' }),
  ).toBeVisible();
});

test('registration shows backend errors under the fields', async ({ page }) => {
  await mockIdentity(page, {
    signUp: {
      status: 400,
      body: {
        code: 'VALIDATION_FAILED',
        reason: 'Popraw zaznaczone pola.',
        errors: {
          email: [{ code: 'EMAIL_TAKEN', message: 'Ten e-mail jest zajęty.' }],
        },
      },
    },
  });
  await page.goto('/register');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByLabel('Powtórz hasło').fill(TEST_PASSWORD);
  await page.getByText('Akceptuję').click();
  await page.getByRole('button', { name: 'Utwórz konto', exact: true }).click();
  await expect(page.locator('#register-email-error')).toHaveText(
    'Ten e-mail jest już zajęty.',
  );
});

test('successful registration asks to check the inbox', async ({ page }) => {
  await mockIdentity(page);
  await page.goto('/register');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByLabel('Powtórz hasło').fill(TEST_PASSWORD);
  await page.getByText('Akceptuję').click();
  await page.getByRole('button', { name: 'Utwórz konto', exact: true }).click();
  await expect(
    page.getByRole('status').filter({ hasText: 'Sprawdź skrzynkę' }),
  ).toContainText(`Wysłaliśmy link na ${TEST_USER.email}.`);
  await page.getByRole('button', { name: 'Wróć do logowania' }).click();
  await expect(page).toHaveURL(/\/login$/);
});
