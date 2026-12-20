import {
  type APIRequestContext,
  type BrowserContext,
  request,
} from '@playwright/test';
import { BASE, type Lang, PASSWORD, TERMS_VERSION } from './env';
import { pickupFiles, waitForMail } from './mail';
import { freshCode } from './totp';

let counter = 0;
const stamp = Date.now().toString(36);
/** Synthetic address, unique per run and call: only `m1-*@example.test` is ever used. */
const syntheticEmail = (tag: string): string =>
  `m1-${tag}-${stamp}${counter++}@example.test`;

export interface Account {
  email: string;
  password: string;
  /** Base32 secret when two-step verification is on. */
  secret?: string;
  recoveryCodes?: string[];
}

interface TwoFactorEnableResult {
  recoveryCodes?: string[];
}

/** Registers and confirms a password account through the public API (mail-pickup link, no SQL). */
export async function registerAccount(
  tag: string,
  lang: Lang = 'pl',
  fixedEmail?: string,
): Promise<Account> {
  const email = fixedEmail ?? syntheticEmail(tag);
  const api = await request.newContext({ baseURL: BASE });
  try {
    const before = pickupFiles();
    const signUp = await api.post('/Identity/SignUp', {
      data: { email, language: lang },
    });
    if (!signUp.ok()) throw new Error(`SignUp ${signUp.status()}`);
    const mail = await waitForMail(before, email, 'complete-sign-up');
    const token = /token=([^&#\s"]+)/.exec(mail.link ?? '')?.[1];
    if (!token) throw new Error('no sign-up token in the mail');
    const complete = await api.post('/Identity/SignUp/Complete', {
      data: {
        token,
        password: PASSWORD,
        acceptTerms: true,
        termsVersion: TERMS_VERSION,
        language: lang,
      },
    });
    if (!complete.ok()) throw new Error(`SignUp/Complete ${complete.status()}`);
  } finally {
    await api.dispose();
  }
  return { email, password: PASSWORD };
}

/** Signs in through the API of the given context, so its pages are authenticated. Returns the response status. */
async function signInApi(
  api: APIRequestContext,
  account: Account,
  password = account.password,
): Promise<{ status: number; body: Record<string, unknown> }> {
  const r = await api.post('/Identity/SignIn', {
    data: { email: account.email, password, rememberMe: false },
  });
  const body = (await r.json().catch(() => ({}))) as Record<string, unknown>;
  return { status: r.status(), body };
}

/** Turns two-step verification on for a registered account (sign-in, setup, enable with a computed code). */
export async function enableTwoFactor(account: Account): Promise<Account> {
  const api = await request.newContext({ baseURL: BASE });
  try {
    const s = await signInApi(api, account);
    if (s.status !== 200) throw new Error(`SignIn ${s.status}`);
    const setup = await api.post('/Identity/TwoFactor/Setup', {
      data: { password: account.password },
    });
    if (!setup.ok()) throw new Error(`TwoFactor/Setup ${setup.status()}`);
    const { secret } = (await setup.json()) as { secret: string };
    const enable = await api.post('/Identity/TwoFactor/Enable', {
      data: { code: await freshCode(secret) },
    });
    if (!enable.ok()) throw new Error(`TwoFactor/Enable ${enable.status()}`);
    const body = (await enable.json().catch(() => ({}))) as
      TwoFactorEnableResult | string[];
    const recoveryCodes = Array.isArray(body) ? body : body.recoveryCodes;
    return { ...account, secret, recoveryCodes };
  } finally {
    await api.dispose();
  }
}

/** Signs a browser context in as the account (with the second step when it has one). */
export async function signInContext(
  context: BrowserContext,
  account: Account,
): Promise<void> {
  const r = await signInApi(context.request, account);
  if (r.status === 200 && r.body['code'] === 'TWO_FACTOR_REQUIRED') {
    // The window may have been used by an earlier process (the server refuses a replay): retry in the next one.
    let status = 0;
    for (let attempt = 0; attempt < 3 && status !== 200; attempt++) {
      const tf = await context.request.post('/Identity/SignIn/TwoFactor', {
        data: {
          challenge: (
            (attempt === 0 ? r : await signInApi(context.request, account))
              .body as Record<string, unknown>
          )['challenge'],
          code: await freshCode(account.secret ?? ''),
        },
      });
      status = tf.status();
    }
    if (status !== 200) throw new Error(`SignIn/TwoFactor ${status}`);
  } else if (r.status !== 200) {
    throw new Error(`SignIn ${r.status}`);
  }
}
