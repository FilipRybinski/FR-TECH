import { expect, test } from '@playwright/test';

import {
  mockIdentity,
  TEST_PASSWORD,
  TEST_USER,
  VALID_TOKEN,
} from './support/identity-mock';

test('"I can\'t use the second step" mails a link, the link starts the delayed switch-off', async ({
  page,
}) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  await page.goto('/login');
  await page.getByLabel('E-mail').fill(TEST_USER.email);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Zaloguj się', exact: true }).click();
  await page
    .getByRole('button', { name: 'Nie mam dostępu do drugiego kroku' })
    .click();
  await expect(page.getByText('72 godziny')).toBeVisible();
  await expect(page.getByLabel('E-mail')).toHaveValue(TEST_USER.email);
  await page.getByRole('button', { name: 'Wyślij link' }).click();
  await expect(page.getByText('wysłaliśmy na ten adres link')).toBeVisible();

  await page.goto(`/disable-two-factor#token=${VALID_TOKEN}`);
  await expect(page).not.toHaveURL(/token/);
  await expect(page.getByTestId('disable-trusted')).toBeVisible();
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page
    .getByRole('button', { name: 'Poproś o wyłączenie weryfikacji' })
    .click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Prośba przyjęta',
  );
  await expect(page.getByTestId('disable-deadline')).toBeVisible();
});

test('"Anuluj prośbę" on the confirmation screen cancels through the link (a8c)', async ({
  page,
}) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  await page.goto(`/disable-two-factor#token=${VALID_TOKEN}`);
  await page.getByLabel('Hasło', { exact: true }).fill(TEST_PASSWORD);
  await page
    .getByRole('button', { name: 'Poproś o wyłączenie weryfikacji' })
    .click();
  await page.getByTestId('disable-cancel').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Prośba anulowana',
  );
});

test('without a configured address nothing about the administrator is shown', async ({
  page,
}) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  await page.goto(`/disable-two-factor#token=${VALID_TOKEN}`);
  await expect(page.getByTestId('admin-contact-note')).toHaveCount(0);
  await expect(page.getByTestId('admin-contact-link')).toHaveCount(0);
});

test('an unknown browser gets the 14 days form without a password field', async ({
  page,
}) => {
  await mockIdentity(page, {
    twoFactorEnabled: true,
    disableTrustedBrowser: false,
  });
  await page.goto(`/disable-two-factor#token=${VALID_TOKEN}`);
  await expect(page.getByTestId('disable-unknown')).toBeVisible();
  await expect(page.getByLabel('Hasło', { exact: true })).toHaveCount(0);
  await page
    .getByRole('button', { name: 'Poproś o wyłączenie weryfikacji' })
    .click();
  await expect(page.getByText('Zwłoka trwa 14 dni')).toBeVisible();
});

test('a used link on /disable-two-factor is a dead link', async ({ page }) => {
  await mockIdentity(page, { twoFactorEnabled: true });
  await page.goto('/disable-two-factor#token=stary');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Ten link już nie działa',
  );
});

test('"To nie ja": the link only asks, the button secures the account', async ({
  page,
}) => {
  await mockIdentity(page, { twoFactorEnabled: true, disablePending: true });
  await page.goto(`/not-me#token=${VALID_TOKEN}`);
  await expect(page).not.toHaveURL(/token/);
  await expect(
    page.getByText('odłączymy połączenia Google z ostatnich 7 dni'),
  ).toBeVisible();
  await page.getByTestId('not-me-confirm').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Konto zabezpieczone',
  );
  await expect(
    page.getByRole('button', { name: 'Przejdź do logowania' }),
  ).toBeVisible();
});

test('"To nie ja" with an unknown or used link says it no longer works', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/not-me#token=zly');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(
    'Ten link już nie działa',
  );
});

test('the banner shows in the panel while a request waits and cancelling hides it', async ({
  page,
}) => {
  await mockIdentity(page, {
    signedIn: true,
    twoFactorEnabled: true,
    disablePending: true,
  });
  await page.goto('/app/dashboard');
  const banner = page.getByTestId('two-factor-banner');
  await expect(banner).toContainText('Trwa prośba o wyłączenie');
  await banner.getByRole('button', { name: 'Anuluj prośbę' }).click();
  await expect(banner).toBeHidden();
});

test('settings show the waiting request and the trusted browsers', async ({
  page,
}) => {
  await mockIdentity(page, {
    signedIn: true,
    twoFactorEnabled: true,
    disablePending: true,
  });
  await page.goto('/app/settings/security');
  await expect(page.getByTestId('disable-pending')).toContainText(
    'Trwa prośba o wyłączenie',
  );
  const card = page.getByTestId('trusted-browsers');
  await expect(card).toContainText('Chrome na Windows');
  await expect(card).toContainText('Ta przeglądarka');
  await card.getByRole('button', { name: 'Usuń wszystkie' }).click();
  await expect(card).toContainText('Brak zaufanych przeglądarek.');
});
