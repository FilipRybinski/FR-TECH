import type { Page, Route } from '@playwright/test';
import * as z from 'zod/mini';

export const REAUTH_PASSWORD = 'Haslo-123456';
export const REAUTH_CODE = '123456';

interface ReauthMockOptions {
  /** The person already confirmed in the last 10 minutes. */
  confirmed?: boolean;
  /** The account has a password (c1) or only Google / e-mail code (c2). */
  hasPassword?: boolean;
  /** 2FA account: a second step follows the first way (c4). */
  twoFactor?: boolean;
  googleLinked?: boolean;
  /** `Retry-After` seconds of a lock on the first wrong password (c8). */
  lockSeconds?: number;
}

function json(route: Route, status: number, body: unknown, headers = {}) {
  return route.fulfill({
    status,
    contentType: 'application/json',
    headers,
    body: JSON.stringify(body),
  });
}

/** A small stateful stand-in of `/Identity/Reauth/*` (docs/ARCHITECTURE.md § 3.2). */
export async function mockReauth(
  page: Page,
  options: ReauthMockOptions = {},
): Promise<{ answered: () => number }> {
  let confirmed = options.confirmed ?? false;
  let firstStepDone = false;
  let attempts = 0;
  const hasPassword = options.hasPassword ?? true;
  const result = () => ({
    confirmed,
    secondStepRequired: !confirmed && firstStepDone,
    validUntil: confirmed ? new Date(Date.now() + 600_000).toISOString() : null,
  });
  const firstStep = () => {
    firstStepDone = true;
    confirmed = !options.twoFactor;
  };

  await page.route('**/Identity/Reauth', (route) =>
    json(route, 200, {
      confirmed,
      validUntil: null,
      expired: false,
      firstStepDone,
      hasPassword,
      googleLinked: options.googleLinked ?? false,
      twoFactor: options.twoFactor ?? false,
      hasRecoveryCodes: true,
    }),
  );
  await page.route('**/Identity/Reauth/Password', (route) => {
    const sent = z
      .object({ password: z.optional(z.string()) })
      .parse(route.request().postDataJSON());
    if (options.lockSeconds && attempts++ === 0)
      return json(
        route,
        429,
        { code: 'TOO_MANY_REQUESTS' },
        { 'Retry-After': String(options.lockSeconds) },
      );
    if (sent.password !== REAUTH_PASSWORD)
      return json(route, 400, { code: 'INVALID_PASSWORD', attemptsLeft: 2 });
    firstStep();
    return json(route, 200, result());
  });
  await page.route('**/Identity/Reauth/TwoFactor', (route) => {
    const sent = z
      .object({ code: z.optional(z.string()) })
      .parse(route.request().postDataJSON());
    if (sent.code !== REAUTH_CODE)
      return json(route, 400, { code: 'INVALID_TWO_FACTOR_CODE' });
    confirmed = true;
    return json(route, 200, result());
  });
  await page.route('**/Identity/Reauth/EmailCode/Request', (route) =>
    json(route, 200, { resendInSeconds: 60 }),
  );
  await page.route('**/Identity/Reauth/EmailCode', (route) => {
    const sent = z
      .object({ code: z.optional(z.string()) })
      .parse(route.request().postDataJSON());
    if (sent.code !== REAUTH_CODE)
      return json(route, 400, { code: 'INVALID_SIGN_IN_CODE' });
    firstStep();
    return json(route, 200, result());
  });
  return { answered: () => attempts };
}
