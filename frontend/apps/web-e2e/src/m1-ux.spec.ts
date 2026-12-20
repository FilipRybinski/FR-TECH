import { expect, test } from '@playwright/test';

import { mockIdentity, VALID_TOKEN } from './support/identity-mock';
import { mockReauth, REAUTH_PASSWORD } from './support/reauth-mock';

/** M1 corrections after the mockup comparison: b9, a1e and cact (the empty admin contact is in two-factor-disable.spec.ts). */

test('b9: /login?method=code opens the code tab, focuses the e-mail field and leaves no marker in the address', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto('/login?method=code');
  await expect(page).toHaveURL(/\/login$/);
  await expect(
    page.getByRole('button', { name: 'Kod z e-maila', pressed: true }),
  ).toBeVisible();
  await expect(page.locator('#code-email')).toBeFocused();
});

test('a1e: the password error comes before the requirements list and is part of the field description', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto(`/reset-password#token=${VALID_TOKEN}`);
  const field = page.getByLabel('Nowe hasło', { exact: true });
  await field.fill('Abcdefghij');
  await page.getByLabel('Powtórz nowe hasło').fill('Abcdefghij');
  await field.blur();
  const error = page.locator('#reset-password-error');
  await expect(error).toBeVisible();
  await expect(field).toHaveAttribute(
    'aria-describedby',
    'reset-password-error reset-password-rules',
  );
  const errorBeforeList = await page.evaluate(() => {
    const e = document.getElementById('reset-password-error');
    const l = document.getElementById('reset-password-rules');
    return (
      !!e &&
      !!l &&
      !!(e.compareDocumentPosition(l) & Node.DOCUMENT_POSITION_FOLLOWING)
    );
  });
  expect(errorBeforeList).toBe(true);
});

test('cact: a confirmation closes the window without a snackbar and is announced politely', async ({
  page,
}) => {
  await mockIdentity(page, { signedIn: true });
  await mockReauth(page);
  await page.goto('/app/settings/profile');
  await page.getByRole('button', { name: 'Zmień adres' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Obecne hasło').fill(REAUTH_PASSWORD);
  await dialog.getByRole('button', { name: 'Potwierdź' }).click();
  await expect(dialog.getByLabel('Nowy adres e-mail')).toBeVisible();
  const live = page.locator('.cdk-live-announcer-element[aria-live="polite"]');
  await expect(live).toContainText('Potwierdzone. Przez 10 minut');
  await expect(
    page.getByRole('status').filter({ hasText: 'Potwierdzone' }),
  ).toHaveCount(0);
});

for (const width of [320, 768, 1280]) {
  test(`b9: the actions are as wide as the content column (mockup, ±2 px) at ${width} px`, async ({
    page,
  }) => {
    await mockIdentity(page);
    await page.setViewportSize({ width, height: 900 });
    await page.goto('/google-failed');
    const retry = page.getByTestId('google-failed-retry');
    await expect(retry).toBeVisible();
    const box = async (locator: typeof retry) => {
      const found = await locator.boundingBox();
      if (!found) throw new Error('no box');
      return found;
    };
    const retryBox = await box(retry);
    const codeBox = await box(page.getByTestId('google-failed-code'));
    const alertBox = await box(page.getByTestId('google-failed'));
    // mockup content column: card width (≤1064) × 56 % (≤480) minus 2 × 24 px; 2 × 16 px at 320 px
    const card = Math.min(1064, width) - 2;
    const expected = width < 761 ? card - 32 : Math.min(480, card * 0.56) - 48;
    for (const b of [retryBox, codeBox, alertBox]) {
      expect(Math.abs(b.width - expected)).toBeLessThanOrEqual(2);
    }
    expect(retryBox.height).toBeGreaterThanOrEqual(48);
    const h1 = await page.getByRole('heading', { level: 1 }).boundingBox();
    expect(h1?.height ?? 0).toBeLessThanOrEqual(width === 320 ? 85 : 80);
  });
}

test('a1e: the password form has no icon tile, saves with "Zapisz nowe hasło" and shows the error with an icon', async ({
  page,
}) => {
  await mockIdentity(page);
  await page.goto(`/reset-password#token=${VALID_TOKEN}`);
  await expect(
    page.getByRole('button', { name: 'Zapisz nowe hasło' }),
  ).toBeDisabled();
  await expect(page.locator('app-screen-heading span.size-12')).toHaveCount(0);
  const field = page.getByLabel('Nowe hasło', { exact: true });
  await field.fill('Abcdefghij');
  await field.blur();
  await expect(page.locator('#reset-password-error ng-icon')).toBeVisible();
});
