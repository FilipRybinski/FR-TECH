import { expect, type Page, test } from '@playwright/test';

import {
  mockIdentity,
  TEST_PASSWORD,
  TEST_USER,
  TERMS_CHANGED_TOKEN,
  TWO_FACTOR_CODE,
  TWO_FACTOR_TOKEN,
  VALID_TOKEN,
} from './support/identity-mock';

test.beforeEach(async ({ page }) => {
  await mockIdentity(page);
});

test('"forgot password" sends a link for the typed e-mail', async ({
  page,
}) => {
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByRole('button', { name: 'Nie pamiętasz hasła?' }).click();
  await expect(page).toHaveURL(/\/forgot-password$/);
  await expect(page.getByLabel('E-mail')).toHaveValue(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij link' }).click();
  await expect(
    page.getByRole('status').filter({ hasText: 'Sprawdź skrzynkę' }),
  ).toBeVisible();
  await expect(page.getByText(/wyślij ponownie za 0:5\d/)).toBeVisible();
});

test('wrong password offers a new registration link', async ({ page }) => {
  await page.goto('/login');
  await page.getByLabel('E-mail').fill('nowa@example.pl');
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await page.getByRole('button', { name: 'Wyślij link ponownie' }).click();
  await expect(
    page.getByRole('status').filter({ hasText: 'Prośba przyjęta' }),
  ).toBeVisible();
});

async function finishSignUp(page: Page) {
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByLabel('Powtórz hasło').fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Dalej' }).click();
  await page
    .getByRole('checkbox', { name: 'Akceptuję tę wersję regulaminu.' })
    .check();
  await page.getByRole('button', { name: 'Utwórz konto' }).click();
}

test('the sign-up link in the address fragment creates the account and leaves no token in the address', async ({
  page,
}) => {
  await page.goto(`/complete-sign-up#token=${VALID_TOKEN}`);
  await expect(page).not.toHaveURL(/token/);
  await finishSignUp(page);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Konto jest aktywne',
  );
});

test('a used sign-up link is unavailable', async ({ page }) => {
  await page.goto('/complete-sign-up#token=used');
  await finishSignUp(page);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Link jest niedostępny',
  );
});

test('a sign-up link without a token is unavailable', async ({ page }) => {
  await page.goto('/complete-sign-up');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Link jest niedostępny',
  );
});

test('a changed Terms version returns to registration with the warning and no token', async ({
  page,
}) => {
  // No service worker (as in dev): the page reloads at once instead of waiting for a new app version.
  await page.addInitScript(() => {
    Reflect.deleteProperty(Navigator.prototype, 'serviceWorker');
  });
  await page.goto(`/complete-sign-up#token=${TERMS_CHANGED_TOKEN}`);
  await finishSignUp(page);
  await expect(page.getByTestId('terms-changed-warning')).toBeVisible();
  await expect(page).not.toHaveURL(/token|terms=/);
});

test('the old confirmation address opens the sign-up page', async ({
  page,
}) => {
  await page.goto('/confirm-email?token=old');
  await expect(page).toHaveURL(/\/complete-sign-up$/);
});

test('the reset link sets a new password', async ({ page }) => {
  await page.goto(`/reset-password#token=${VALID_TOKEN}`);
  await expect(page.getByLabel('Nowe hasło', { exact: true })).toBeVisible();
  await expect(page).toHaveURL(/\/reset-password$/);
  await page.getByLabel('Nowe hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByLabel('Powtórz nowe hasło').fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zmień hasło' }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Hasło zostało zmienione',
  );
});

test('the reset link of a two-step account asks for a code and keeps the form on a wrong one', async ({
  page,
}) => {
  await page.goto(`/reset-password#token=${TWO_FACTOR_TOKEN}`);
  await page.getByLabel('Nowe hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByLabel('Powtórz nowe hasło').fill(TEST_PASSWORD);
  await expect(page.getByText('Krok 1 z 2')).toBeVisible();
  await page.getByRole('button', { name: 'Dalej' }).click();
  await expect(page.getByText('Krok 2 z 2')).toBeVisible();
  await page.getByTestId('reset-code').fill('000000');
  await page.getByRole('button', { name: 'Zmień hasło' }).click();
  await expect(page.getByText('Ten kod nie pasuje.').first()).toBeVisible();
  await page.getByTestId('reset-code').fill(TWO_FACTOR_CODE);
  await page
    .getByRole('button', { name: /Spróbuj ponownie|Zmień hasło/ })
    .click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Hasło zostało zmienione',
  );
});

test('unsubscribing needs a click first', async ({ page }) => {
  const calls: string[] = [];
  page.on('request', (request) => {
    if (request.url().includes('/Identity/Unsubscribe'))
      calls.push(request.url());
  });
  await page.goto(`/unsubscribe?token=${VALID_TOKEN}`);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Wyłączyć powiadomienia e-mail?',
  );
  expect(calls).toHaveLength(0);
  await page
    .getByRole('button', { name: 'Wyłącz powiadomienia e-mail' })
    .click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Powiadomienia e-mail wyłączone',
  );
  await expect(page.getByText('a•••@example.pl')).toBeVisible();
});

test('a bad unsubscribe link says it is no longer valid', async ({ page }) => {
  await page.goto('/unsubscribe?token=old');
  await page
    .getByRole('button', { name: 'Wyłącz powiadomienia e-mail' })
    .click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Link jest nieaktualny',
  );
});

test('a server error shows a snackbar', async ({ page }) => {
  await page.route('**/Identity/SignIn', (route) =>
    route.fulfill({ status: 503, contentType: 'application/json', body: '{}' }),
  );
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  const snackbar = page.getByRole('region', {
    name: 'Powiadomienia o akcjach',
  });
  await expect(snackbar.getByRole('alert')).toContainText('Coś poszło nie tak');
  await snackbar.getByRole('button', { name: 'Zamknij powiadomienie' }).click();
  await expect(snackbar.getByRole('alert')).toHaveCount(0);
});

test('a used-up reset link says so upfront, without showing the form', async ({
  page,
}) => {
  await page.goto('/reset-password#token=used-up');
  await expect(
    page.getByRole('heading', { name: 'Ten link już nie działa' }),
  ).toBeVisible();
  await expect(page.getByLabel('Nowe hasło', { exact: true })).toHaveCount(0);
  await expect(page).toHaveURL(/\/reset-password$/);
});

test('a reset link whose check fails still shows the form', async ({
  page,
}) => {
  await page.route('**/Identity/ResetPassword/Check', (route) =>
    route.fulfill({ status: 503 }),
  );
  await page.goto(`/reset-password#token=${VALID_TOKEN}`);
  await expect(page.getByLabel('Nowe hasło', { exact: true })).toBeVisible();
});

test('an older reset link with ?token= still works and the address is cleaned', async ({
  page,
}) => {
  await page.goto(`/reset-password?token=${VALID_TOKEN}`);
  await expect(page.getByLabel('Nowe hasło', { exact: true })).toBeVisible();
  await expect(page).toHaveURL(/\/reset-password$/);
});

test('a reset link without a token is expired at once', async ({ page }) => {
  await page.goto('/reset-password');
  await expect(
    page.getByRole('heading', { name: 'Ten link już nie działa' }),
  ).toBeVisible();
  await page.getByText('Poproś o nowy link', { exact: true }).click();
  await expect(page).toHaveURL(/\/forgot-password$/);
});
