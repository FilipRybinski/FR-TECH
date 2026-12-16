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

for (const language of ['pl', 'en']) {
  for (const theme of ['dark', 'light']) {
    test(`a long code recipient fits at 320 px (${language}, ${theme})`, async ({
      page,
    }) => {
      const email =
        'ux-audit-1234567890123456789012345678901234567890@example.invalid';
      await mockIdentity(page);
      await page.setViewportSize({ width: 320, height: 640 });
      await page.goto('/login');
      if (theme === 'light') {
        await page
          .getByRole('button', { name: 'Przełącz tryb jasny / ciemny' })
          .click();
        await expect(page.locator('html')).not.toHaveClass(/\bdark\b/);
      } else {
        await expect(page.locator('html')).toHaveClass(/\bdark\b/);
      }
      if (language === 'en') {
        await page
          .getByRole('button', { name: 'Język: polski. Zmień na angielski' })
          .click();
      }
      await expect(page.locator('html')).toHaveAttribute('lang', language);

      const codeLabel = language === 'pl' ? 'Kod z e-maila' : 'Email code';
      await page.getByRole('button', { name: codeLabel }).click();
      // Wait for the code form: the password form has an "E-mail" field too, and
      // filling it before the switch renders loses the value.
      const send = page.getByRole('button', {
        name: language === 'pl' ? 'Wyślij kod' : 'Send code',
        exact: true,
      });
      await expect(send).toBeVisible();
      await page.getByLabel('E-mail').fill(email);
      await send.click();
      await expect(page.getByText(email)).toBeVisible();
      const code = page.getByLabel(codeLabel);
      await expect(code).toBeVisible();
      await expect
        .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
        .toBe(320);
      const { left, right } = await code.evaluate((input) => {
        const bounds = input.getBoundingClientRect();
        return { left: bounds.left, right: bounds.right };
      });
      expect(left).toBeGreaterThanOrEqual(0);
      expect(right).toBeLessThanOrEqual(320);
    });
  }
}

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
  await expect(page.getByText('Nieprawidłowy e-mail lub hasło.')).toBeVisible();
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

test('the create-account link opens registration and the sign-in link comes back', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login');
  await expect(page.getByRole('tab')).toHaveCount(0);
  await page.getByRole('button', { name: 'Utwórz konto', exact: true }).click();
  await expect(page).toHaveURL(/\/register$/);
  await expect(page).toHaveTitle('Rejestracja | FR-TECH');
  await expect(
    page.getByRole('heading', { name: 'Utwórz konto' }),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test('registration by link needs only the e-mail and shows the same screen for any address', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/register');
  await expect(page.getByLabel('Hasło', { exact: true })).toHaveCount(0);
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij link' }).click();
  await expect(
    page.getByRole('status').filter({ hasText: 'Prośba przyjęta' }),
  ).toContainText(TEST_USER.email);
  await page.getByRole('button', { name: 'Wróć do logowania' }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test('registration shows the limit under the field', async ({ page }) => {
  await mockIdentity(page, {
    signUp: {
      status: 429,
      body: { code: 'TOO_MANY_ATTEMPTS', retryAfterSeconds: 60 },
    },
  });
  await page.goto('/register');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij link' }).click();
  await expect(page.getByText('Za dużo prób z tej sieci')).toBeVisible();
});

test('"Zapamiętaj mnie" on the code tab is sent with the code', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login');
  await page.getByRole('button', { name: 'Kod z e-maila' }).click();
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Zapamiętaj mnie').check();
  await page.getByRole('button', { name: 'Wyślij kod', exact: true }).click();
  await page.getByLabel('Kod z e-maila').fill(SIGN_IN_CODE);
  const request = page.waitForRequest('**/Identity/SignIn/Code');
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  expect((await request).postDataJSON()).toMatchObject({ rememberMe: true });
  await expect(page).toHaveURL(/\/app\/dashboard$/);
});

test('"Użyj kodu z e-maila" on the register screen opens the code tab', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/register');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Użyj kodu z e-maila' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(
    page.getByRole('button', { name: 'Kod z e-maila' }),
  ).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByLabel('E-mail')).toHaveValue(TEST_USER.email);
});
