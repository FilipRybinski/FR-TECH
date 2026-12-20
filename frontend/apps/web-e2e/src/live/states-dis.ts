import { expect, request, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { signInContext, type Account } from './support/accounts';
import { BASE, EVIDENCE } from './support/env';
import { pickupFiles, waitForMail } from './support/mail';
import { awaitCooldown } from './support/flows';
import { poolTwoFactor } from './support/pool';
import { type LiveState } from './support/types';

/**
 * a8…a8d, d8, d9: two chains, each in one browser session and on its own fresh account with two-step verification.
 * Trusted: signed in with the app code (so the browser is trusted), the request goes through the link and the password.
 * Unknown: a visitor without cookies, the link only.
 */
const linksFile = path.join(EVIDENCE, 'dis-links.json');
const links: Record<string, string> = new Proxy(
  {},
  {
    get: (_t, key: string) =>
      (fs.existsSync(linksFile)
        ? JSON.parse(fs.readFileSync(linksFile, 'utf8'))
        : {})[key],
    set: (_t, key: string, value: string) => {
      const all = fs.existsSync(linksFile)
        ? JSON.parse(fs.readFileSync(linksFile, 'utf8'))
        : {};
      fs.writeFileSync(linksFile, JSON.stringify({ ...all, [key]: value }));
      return true;
    },
  },
);

async function requestLink(
  account: Account,
  key: string,
  context?: import('@playwright/test').BrowserContext,
): Promise<string> {
  await awaitCooldown(`disable:${account.email}`);
  const before = pickupFiles();
  const api = context
    ? context.request
    : await request.newContext({ baseURL: BASE });
  const r = await api.post('/Identity/TwoFactor/DisableRequest/Link', {
    data: { email: account.email },
  });
  expect(r.status()).toBe(204);
  const mail = await waitForMail(before, account.email, 'disable-two-factor');
  links[key] = mail.link as string;
  return links[key];
}

const send = (page: Page) =>
  page
    .getByRole('button', { name: /Poproś o wyłączenie|Request|Ask/i })
    .click();

const trustedOpen = async ({
  context,
  page,
}: {
  context: import('@playwright/test').BrowserContext;
  page: Page;
}) => {
  const account = await poolTwoFactor('disChainT', 'dis-chain-t');
  await signInContext(context, account);
  await page.goto(await requestLink(account, 'T', context));
  await expect(page.getByTestId('disable-trusted')).toBeVisible();
};

const unknownOpen = async ({ page }: { page: Page }) => {
  const account = await poolTwoFactor('disChainU', 'dis-chain-u');
  await page.goto(await requestLink(account, 'U'));
  await expect(page.getByTestId('disable-unknown')).toBeVisible();
};

const fillPassword = async (page: Page) => {
  const account = await poolTwoFactor('disChainT', 'dis-chain-t');
  await page.locator('#disable-password').fill(account.password);
};

export const STATES_DIS: LiveState[] = [
  {
    id: 'a8',
    title: 'Brak telefonu i kodów (zaufana przeglądarka)',
    kind: 'L',
    session: 'dt',
    reach: trustedOpen,
  },
  {
    id: 'a8e',
    title: 'Prośba o wyłączenie: brak połączenia',
    kind: 'L-sieć',
    session: 'dt',
    reach: async ({ page }) => {
      await fillPassword(page);
      await page.route('**/Identity/TwoFactor/DisableRequest', (r) =>
        r.abort('connectionfailed'),
      );
      await send(page);
      await page.waitForTimeout(700);
      await page.unroute('**/Identity/TwoFactor/DisableRequest');
    },
  },
  {
    id: 'a8w',
    title: 'Prośba przyjęta (zaufana przeglądarka)',
    kind: 'L',
    session: 'dt',
    reach: async ({ page }) => {
      await fillPassword(page);
      await send(page);
      await expect(page.getByTestId('disable-deadline')).toBeVisible();
    },
  },
  {
    id: 'd8',
    title: 'Baner w aplikacji: trwa prośba',
    kind: 'L',
    session: 'dt',
    reach: async ({ page }) => {
      await page.goto('/app/settings/security');
      await expect(page.getByTestId('two-factor-banner')).toContainText(
        /Trwa prośba|request/i,
      );
    },
  },
  {
    id: 'd9',
    title: 'Ustawienia: zaufane przeglądarki',
    kind: 'L',
    session: 'dt',
    reach: async ({ page }) => {
      await page.goto('/app/settings/security');
      await expect(page.getByTestId('trusted-browsers')).toBeVisible();
    },
  },
  {
    id: 'a8c',
    title: 'Prośba anulowana',
    kind: 'L',
    session: 'dt',
    endSession: true,
    reach: async ({ page }) => {
      await page.goto(links['T']);
      await expect(page.getByTestId('disable-cancel')).toBeVisible();
      await page.getByTestId('disable-cancel').click();
      await expect(page.getByTestId('disable-secure')).toBeVisible();
    },
  },
  {
    id: 'a8u',
    title: 'Brak telefonu i kodów (nieznana przeglądarka)',
    kind: 'L',
    session: 'du',
    reach: unknownOpen,
  },
  {
    id: 'a8wu',
    title: 'Prośba przyjęta (nieznana przeglądarka)',
    kind: 'L',
    session: 'du',
    reach: async ({ page }) => {
      await send(page);
      await expect(page.getByTestId('disable-deadline')).toBeVisible();
    },
  },
  {
    id: 'a8d',
    title: 'Weryfikacja dwuetapowa wyłączona (po zwłoce)',
    kind: 'L-czas',
    session: 'du',
    endSession: true,
    reach: async ({ page }) => {
      const account = await poolTwoFactor('disChainU', 'dis-chain-u');
      const sql = (set: string) =>
        execFileSync('docker', [
          'exec',
          'fr-tech-local-postgres-1',
          'psql',
          '-U',
          'postgres',
          '-d',
          'FrTechIdentity',
          '-c',
          `update "TwoFactorDisableRequests" set ${set} where "State"='Pending' and "UserId"=(select "Id" from "Identities" where lower("Email")=lower('${account.email}'))`,
        ]);
      // Only the dates of this synthetic request move: the deadline is due, and the executor must first send both reminders
      // (it waits 24 h after the final one), so their "sent" stamps are set back as well after the executor has sent them.
      sql(
        `"DeadlineAt"=now() at time zone 'utc' - interval '1 minute', "HalfReminderAt"=now() at time zone 'utc' - interval '2 minutes', "FinalReminderAt"=now() at time zone 'utc' - interval '2 minutes'`,
      );
      await page.waitForTimeout(100_000);
      sql(
        `"HalfReminderSentAt"=now() at time zone 'utc' - interval '26 hours', "FinalReminderSentAt"=now() at time zone 'utc' - interval '25 hours'`,
      );
      for (let i = 0; i < 12; i++) {
        await page.waitForTimeout(15_000);
        await page.goto(links['U']);
        await page.waitForTimeout(800);
        if (await page.getByTestId('disable-deadline').isHidden()) break;
      }
      await expect(page.getByTestId('disable-deadline')).toBeHidden();
    },
  },
];
