import { expect } from '@playwright/test';
import { type PoolKey, readPool } from './support/pool';
import { fillNewPassword, openResetForm, toCodeStep } from './support/flows';
import { type LiveState } from './support/types';

const NEW = 'Reset-Pass-1!x';
const need = (key: PoolKey) => {
  const a = readPool()[key];
  if (!a) throw new Error(`pool account ${key} missing: run the setup first`);
  return a;
};

const wrongCode = async (page: import('@playwright/test').Page) => {
  await page.locator('#reset-code').fill('000000');
  await page.keyboard.press('Enter');
};

export const STATES_A: LiveState[] = [
  {
    id: 'a1',
    title: 'Nowe hasło (konto z weryfikacją)',
    kind: 'L',
    once: true,
    reach: async ({ page }) => openResetForm(page, need('twofa')),
  },
  {
    id: 'a1b',
    title: 'Nowe hasło (konto bez weryfikacji)',
    kind: 'L',
    once: true,
    reach: async ({ page }) => openResetForm(page, need('plain')),
  },
  {
    id: 'a1e',
    title: 'Nowe hasło: brak cyfry',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('plain'));
      await fillNewPassword(page, 'Abcdefghij');
      await page.locator('#reset-confirmPassword').blur();
      await page.locator('#reset-password').blur();
      await page.waitForTimeout(300);
    },
  },
  {
    id: 'a1m',
    title: 'Różne hasła (konto z weryfikacją)',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await fillNewPassword(page, NEW, `${NEW}z`);
      await page.locator('#reset-confirmPassword').blur();
      await page.waitForTimeout(300);
    },
  },
  {
    id: 'a1bm',
    title: 'Różne hasła (konto bez weryfikacji)',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('plain'));
      await fillNewPassword(page, NEW, `${NEW}z`);
      await page.locator('#reset-confirmPassword').blur();
      await page.waitForTimeout(300);
    },
  },
  {
    id: 'a2',
    title: 'Kod z aplikacji',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
    },
  },
  {
    id: 'a2n',
    title: 'Brak połączenia',
    kind: 'L-sieć',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await page.route('**/Identity/ResetPassword', (r) =>
        r.abort('connectionfailed'),
      );
      await wrongCode(page);
      await page.waitForTimeout(600);
    },
  },
  {
    id: 'a3',
    title: 'Sprawdzanie kodu',
    kind: 'L-sieć',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await page.route(
        '**/Identity/ResetPassword',
        () => new Promise<void>(() => undefined),
      );
      await wrongCode(page);
      await page.waitForTimeout(500);
    },
  },
  {
    id: 'a4',
    title: 'Zły kod z aplikacji',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await wrongCode(page);
      await expect(
        page.locator('#reset-code-error, app-auth-alert').first(),
      ).toBeVisible();
    },
  },
  {
    id: 'a5',
    title: 'Kod zapasowy',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await page
        .getByRole('button', { name: /Nie mam telefonu|No phone|don.t have/i })
        .click();
      await page.waitForTimeout(400);
    },
  },
  {
    id: 'a6',
    title: 'Zły kod zapasowy',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await page
        .getByRole('button', { name: /Nie mam telefonu|No phone|don.t have/i })
        .click();
      await page.locator('#reset-code').fill('abcd-ef01');
      await page.keyboard.press('Enter');
      await page.waitForTimeout(1200);
    },
  },
  {
    id: 'a6f',
    title: 'Zły format kodu zapasowego',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      await page
        .getByRole('button', { name: /Nie mam telefonu|No phone|don.t have/i })
        .click();
      await page.locator('#reset-code').fill('abc');
      await page.keyboard.press('Enter');
      await page.waitForTimeout(500);
    },
  },
  {
    id: 'a7',
    title: 'Za dużo prób (blokada)',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await openResetForm(page, need('twofa'));
      await toCodeStep(page, NEW);
      for (let i = 0; i < 8; i++) {
        if (
          await page
            .locator('#reset-code')
            .isHidden()
            .catch(() => true)
        )
          break;
        await wrongCode(page);
        await page.waitForTimeout(900);
      }
    },
  },
];
