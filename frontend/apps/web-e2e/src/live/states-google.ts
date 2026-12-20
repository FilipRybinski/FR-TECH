/* eslint-disable playwright/no-standalone-expect -- state steps run inside the matrix test */
import { expect, type Page, type Route } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { readPool } from './support/pool';
import { freshCode } from './support/totp';
import { type LiveState } from './support/types';

/**
 * b-series: a visitor signs in with Google as an address that already has a password account (googleTwo, with the second
 * step), proves ownership and links it. One browser session carries b1 → b6, then Settings (b10) and the unlink (b10n).
 * The held confirmation (b5) is released by b6, so "Łączenie w toku" and "Połączono" are the same real request.
 */
const two = () => readPool()['googleTwo']!;
let held: Route | undefined;
let release: (() => void) | undefined;

const startGoogle = async (page: Page, who: string) => {
  await page.goto('/login');
  await page.waitForTimeout(1200);
  await page.getByRole('button', { name: 'Google', exact: true }).click();
  await page.getByRole('checkbox', { name: /regulamin|terms/i }).check();
  await page
    .getByRole('link', { name: /Kontynuuj z Google|Continue with Google/ })
    .click();
  await page.waitForURL(/8090|google-test/, { timeout: 20_000 });
  await page.getByRole('link', { name: who }).click();
};

const field = (page: Page) => page.getByTestId('google-link-code');
const submit = (page: Page) => page.getByTestId('google-link-submit').click();

export const STATES_GOOGLE: LiveState[] = [
  {
    id: 'b1',
    title: 'Ten adres ma już konto',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await startGoogle(page, two().email);
      await expect(page.getByTestId('google-link-by-code')).toBeVisible();
    },
  },
  {
    id: 'b2',
    title: 'Kod z e-maila (oczekujące połączenie)',
    kind: 'L-poczta',
    session: 'g',
    reach: async ({ page }) => {
      await page.getByTestId('google-link-by-code').click();
      await expect(field(page)).toBeVisible();
    },
  },
  {
    id: 'b2e',
    title: 'Zły lub wygasły kod z e-maila',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await field(page).fill('000000');
      await submit(page);
      await expect(page.getByTestId('google-link-wrong').first()).toBeVisible();
    },
  },
  {
    id: 'b2p',
    title: 'Hasło (oczekujące połączenie)',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      // The code view has no way back: a fresh Google round gives a new request to choose the password on.
      await startGoogle(page, two().email);
      await page.getByTestId('google-link-by-password').click();
      await expect(page.getByTestId('google-link-password')).toBeVisible();
    },
  },
  {
    id: 'b3',
    title: 'Weryfikacja dwuetapowa przed połączeniem',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await page.getByTestId('google-link-password').fill(two().password);
      await submit(page);
      await expect(field(page)).toBeVisible();
    },
  },
  {
    id: 'b3e',
    title: 'Zły kod z aplikacji',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await field(page).fill('000000');
      await submit(page);
      await expect(page.getByTestId('google-link-wrong').first()).toBeVisible();
    },
  },
  {
    id: 'b3b',
    title: 'Kod zapasowy przed połączeniem',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await page.getByTestId('google-link-recovery-toggle').click();
      await expect(field(page)).toHaveAttribute('maxlength', '9');
    },
  },
  {
    id: 'b4',
    title: 'Połączyć konto Google?',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await page.getByTestId('google-link-recovery-toggle').click();
      await field(page).fill(await freshCode(two().secret ?? ''));
      await submit(page);
      await expect(page.getByTestId('google-link-confirm')).toBeVisible();
    },
  },
  {
    id: 'b4n',
    title: 'Brak połączenia przy łączeniu',
    kind: 'L-sieć',
    session: 'g',
    reach: async ({ page }) => {
      await page.route('**/Identity/Google/Link/Confirm', (r) =>
        r.abort('connectionfailed'),
      );
      await page.getByTestId('google-link-confirm').click();
      await page.waitForTimeout(800);
      await page.unroute('**/Identity/Google/Link/Confirm');
      await expect(page.getByTestId('google-link-confirm')).toBeVisible();
    },
  },
  {
    id: 'b5',
    title: 'Łączenie w toku',
    kind: 'L-sieć',
    session: 'g',
    reach: async ({ page }) => {
      await page.route('**/Identity/Google/Link/Confirm', (r) => {
        held = r;
      });
      await page.getByTestId('google-link-confirm').click();
      await expect(page.getByTestId('google-link-working')).toBeVisible();
      release = () => void held?.continue();
    },
  },
  {
    id: 'b6',
    title: 'Połączono',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      release?.();
      await page.unroute('**/Identity/Google/Link/Confirm');
      await expect(page.getByTestId('google-link-settings')).toBeVisible();
    },
  },
  {
    id: 'b10',
    title: 'Ustawienia: Google połączone',
    kind: 'L',
    session: 'g',
    reach: async ({ page }) => {
      await page.getByTestId('google-link-settings').click();
      await expect(page.getByTestId('google-unlink')).toBeVisible();
    },
  },
  {
    id: 'b10n',
    title: 'Ustawienia: Google niepołączone',
    kind: 'L',
    session: 'g',
    endSession: true,
    reach: async ({ page }) => {
      await page.getByTestId('google-unlink').click();
      const dialog = page.getByRole('dialog');
      await dialog.locator('#reauth-password').fill(two().password);
      await dialog
        .getByRole('button', { name: /^(Potwierdź|Confirm)$/ })
        .click();
      await dialog
        .locator('#reauth-app')
        .fill(await freshCode(two().secret ?? ''));
      await dialog
        .getByRole('button', { name: /^(Potwierdź|Confirm)$/ })
        .click();
      await page.waitForTimeout(1500);
      const again = page.getByRole('dialog').getByRole('button', {
        name: /^(Potwierdź|Confirm)$/,
      });
      if (await again.isVisible().catch(() => false)) await again.click();
      await expect(page.getByTestId('google-connect')).toBeVisible();
    },
  },
  {
    id: 'b8',
    title: 'Połączenia nie da się dokończyć',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await page.goto('/link-google');
      await expect(page.getByTestId('google-link-unavailable')).toBeVisible();
    },
  },
  {
    id: 'b7',
    title: 'Prośba o połączenie wygasła',
    kind: 'L-czas',
    once: true,
    reach: async ({ page }) => {
      await startGoogle(page, two().email);
      await expect(page.getByTestId('google-link-by-code')).toBeVisible();
      execFileSync('docker', [
        'exec',
        'fr-tech-local-postgres-1',
        'psql',
        '-U',
        'postgres',
        '-d',
        'FrTechIdentity',
        '-c',
        `update "GoogleLinkRequests" set "ExpiresAt"=now() at time zone 'utc' - interval '1 minute' where "UsedAt" is null and "UserId"=(select "Id" from "Identities" where lower("Email")=lower('${two().email}'))`,
      ]);
      await page.reload();
      await expect(page.getByTestId('google-link-expired')).toBeVisible();
    },
  },
  {
    id: 'b9',
    title: 'Google nie potwierdziło adresu',
    kind: 'L',
    once: true,
    reach: async ({ page }) => {
      await startGoogle(page, 'm1-google-unverified@example.test');
      await page.waitForURL(/google-failed/);
      await page.waitForTimeout(800);
    },
  },
];
