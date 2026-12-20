import { expect, type Page, request } from '@playwright/test';
import { type Account } from './accounts';
import fs from 'node:fs';
import path from 'node:path';
import { BASE, EVIDENCE } from './env';
import { pickupFiles, waitForMail } from './mail';

const COOLDOWN_MS = 62_000;
const stampFile = path.join(EVIDENCE, 'last-link-request.json');

/** The token service allows one mail per account and purpose per minute: wait for the window instead of resetting counters. */
export async function awaitCooldown(key: string): Promise<void> {
  const all: Record<string, number> = fs.existsSync(stampFile)
    ? JSON.parse(fs.readFileSync(stampFile, 'utf8'))
    : {};
  const wait = (all[key] ?? 0) + COOLDOWN_MS - Date.now();
  if (wait > 0) await new Promise((r) => setTimeout(r, wait));
  fs.mkdirSync(EVIDENCE, { recursive: true });
  fs.writeFileSync(stampFile, JSON.stringify({ ...all, [key]: Date.now() }));
}

/** Requests a password-reset mail through the public API and returns its link. */
export async function resetLink(account: Account): Promise<string> {
  const api = await request.newContext({ baseURL: BASE });
  try {
    await awaitCooldown(`reset:${account.email}`);
    const before = pickupFiles();
    const r = await api.post('/Identity/ForgotPassword', {
      data: { email: account.email },
    });
    if (!r.ok()) throw new Error(`ForgotPassword ${r.status()}`);
    const mail = await waitForMail(before, account.email, 'reset-password');
    if (!mail.link) throw new Error('no reset link');
    return mail.link;
  } finally {
    await api.dispose();
  }
}

export async function openResetForm(
  page: Page,
  account: Account,
): Promise<void> {
  await page.goto(await resetLink(account));
  await expect(page.locator('#reset-password')).toBeVisible();
}

export async function fillNewPassword(
  page: Page,
  password: string,
  confirm = password,
): Promise<void> {
  await page.locator('#reset-password').fill(password);
  await page.locator('#reset-confirmPassword').fill(confirm);
}

/** Submits the new-password step of an account with two-step verification ("Dalej") and waits for the code field. */
export async function toCodeStep(page: Page, password: string): Promise<void> {
  await fillNewPassword(page, password);
  await page.getByRole('button', { name: /Dalej|Next|Continue/i }).click();
  await expect(page.locator('#reset-code')).toBeVisible();
}
