import type { Page, Route } from '@playwright/test';
import * as z from 'zod/mini';

/** Body of POST /Identity/SignIn, validated like a real backend would. */
const signInBodySchema = z.object({
  email: z.string(),
  password: z.string(),
  rememberMe: z.optional(z.boolean()),
});

/** Body of PUT /Identity/Dashboard. */
const dashboardBodySchema = z.object({
  version: z.number(),
  desktop: z.array(z.unknown()),
  mobile: z.nullable(z.array(z.unknown())),
});

/** IdentityDto as returned by the backend. */
export interface IdentityDto {
  id: string;
  email: string;
  name: string;
  surname: string;
  preferences: {
    theme: 'light' | 'dark' | 'system';
    language: 'pl' | 'en';
    emailNotifications: boolean;
  };
}

export const TEST_USER: IdentityDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'ala@example.pl',
  name: 'Ala',
  surname: 'Kowalska',
  preferences: { theme: 'dark', language: 'pl', emailNotifications: true },
};

/** Tokens the e-mail link pages accept; anything else is InvalidAccountLink. */
export const VALID_TOKEN = 'valid-token';

const invalidLink = { code: 'InvalidAccountLink', reason: 'Link wygasł.' };

export const TEST_PASSWORD = 'haslo1234';

interface MockOptions {
  /** Signed in already when the app starts. */
  signedIn?: boolean;
  /** Response of POST /Identity/SignUp (default: success). */
  signUp?: { status: number; body: unknown };
  /** Status of POST /Identity/UpdatePreferences (default: 200). */
  updatePreferencesStatus?: number;
  /** Body of GET /FeatureFlags/GetFeatureFlags (default: everything on). */
  featureFlags?: Record<string, boolean>;
}

const json = (route: Route, status: number, body: unknown) =>
  route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });

/** Fakes the Identity API (through the Gateway) for one page. */
export async function mockIdentity(page: Page, options: MockOptions = {}) {
  let signedIn = options.signedIn ?? false;

  await page.route('**/FeatureFlags/GetFeatureFlags', (route) =>
    json(
      route,
      200,
      options.featureFlags ?? {
        dashboard: true,
        management: true,
        photoDrop: true,
      },
    ),
  );

  await page.route('**/Identity/IsAuthorized', (route) =>
    json(route, 200, signedIn ? TEST_USER : null),
  );

  // Dashboard layout (B-D1): starts empty; PUT bumps the version.
  let layout: {
    version: number;
    desktop: unknown[];
    mobile: unknown[] | null;
  } = {
    version: 0,
    desktop: [],
    mobile: null,
  };
  await page.route('**/Identity/Dashboard', (route) => {
    if (route.request().method() === 'PUT') {
      const body = dashboardBodySchema.parse(route.request().postDataJSON());
      layout = {
        version: layout.version + 1,
        desktop: body.desktop,
        mobile: body.mobile,
      };
    }
    return json(route, 200, { ...layout, updatedAt: null });
  });
  await page.route('**/Identity/SignIn', (route) => {
    const body = signInBodySchema.parse(route.request().postDataJSON());
    if (body.email === LOCKED_EMAIL) {
      // 5 failed attempts: locked for 5 minutes (D-S3).
      return route.fulfill({
        status: 429,
        contentType: 'application/json',
        headers: { 'Retry-After': '300' },
        body: JSON.stringify({
          code: 'TOO_MANY_ATTEMPTS',
          reason: 'Zbyt wiele nieudanych prób logowania.',
          retryAfterSeconds: 300,
        }),
      });
    }
    if (body.email === UNCONFIRMED_EMAIL) {
      return json(route, 403, {
        code: 'EmailNotConfirmed',
        reason: 'Email not confirmed',
      });
    }
    if (body.email === TEST_USER.email && body.password === TEST_PASSWORD) {
      signedIn = true;
      return json(route, 200, TEST_USER);
    }
    return json(route, 400, {
      code: 'InvalidCredentials',
      reason: 'Invalid Credentials',
    });
  });
  await page.route('**/Identity/SignUp', (route) => {
    // Like the backend: no consent → TERMS_NOT_ACCEPTED.
    const body = signUpBodySchema.parse(route.request().postDataJSON());
    if (!body.acceptTerms) {
      return json(route, 400, {
        code: 'VALIDATION_FAILED',
        errors: { acceptTerms: [{ code: 'TERMS_NOT_ACCEPTED', message: '' }] },
      });
    }
    const response = options.signUp ?? { status: 200, body: TEST_USER };
    return json(route, response.status, response.body);
  });
  // Refresh token: valid while signed in, otherwise SESSION_EXPIRED.
  await page.route('**/Identity/Refresh', (route) =>
    signedIn
      ? json(route, 200, TEST_USER)
      : json(route, 401, {
          code: 'SESSION_EXPIRED',
          reason: 'Sesja wygasła.',
        }),
  );
  await page.route('**/Identity/Logout', (route) => {
    if (route.request().method() !== 'POST')
      return route.fulfill({ status: 405 });
    signedIn = false;
    return json(route, 200, true);
  });
  // Always 204, also for unknown addresses (the backend never says).
  for (const path of ['ResendConfirmationEmail', 'ForgotPassword']) {
    await page.route(`**/Identity/${path}`, (route) =>
      route.fulfill({ status: 204 }),
    );
  }
  for (const path of ['ConfirmEmail', 'ResetPassword']) {
    await page.route(`**/Identity/${path}`, (route) => {
      const body = tokenBodySchema.parse(route.request().postDataJSON());
      return body.token === VALID_TOKEN
        ? route.fulfill({ status: 204 })
        : json(route, 400, invalidLink);
    });
  }
  await page.route('**/Identity/Unsubscribe', (route) => {
    const body = tokenBodySchema.parse(route.request().postDataJSON());
    return body.token === VALID_TOKEN
      ? json(route, 200, { maskedEmail: 'a•••@example.pl' })
      : json(route, 400, invalidLink);
  });
  await page.route('**/Identity/UpdatePreferences', (route) => {
    const status = options.updatePreferencesStatus ?? 200;
    if (status !== 200) return json(route, status, null);
    const changes = preferencesBodySchema.parse(route.request().postDataJSON());
    return json(route, 200, { ...TEST_USER.preferences, ...changes });
  });
  await mockNotifications(page, () => signedIn);
}

/** E-mail of an account that has not been confirmed yet (SignIn → 403). */
export const UNCONFIRMED_EMAIL = 'nowa@example.pl';

/** E-mail locked after too many failed sign-ins (SignIn → 429 TOO_MANY_ATTEMPTS). */
export const LOCKED_EMAIL = 'zablokowana@example.pl';

const tokenBodySchema = z.object({ token: z.string() });
const signUpBodySchema = z.object({
  email: z.string(),
  name: z.string(),
  surname: z.string(),
  password: z.string(),
  acceptTerms: z.optional(z.boolean()),
});
const preferencesBodySchema = z.partial(
  z.object({
    theme: z.string(),
    language: z.string(),
    emailNotifications: z.boolean(),
  }),
);

/** NotificationDto as returned by the backend. */
export const PUBLIC_NOTIFICATION = {
  id: 'n-1',
  type: 'update',
  audience: 'public',
  label: 'Aktualizacja',
  title: 'Nowa wersja FR-TECH',
  text: 'Dodaliśmy powiadomienia.',
  createdAt: '2026-12-05T08:00:00Z',
  read: false,
};

export const USER_NOTIFICATION = {
  id: 'n-2',
  type: 'admin',
  audience: 'user',
  label: 'Administrator',
  title: 'Przerwa techniczna w sobotę',
  text: 'Od 22:00 do 23:00.',
  createdAt: '2026-12-05T09:00:00Z',
  read: false,
};

/** Fakes the Notification API: public list for guests, one admin message for users. */
async function mockNotifications(page: Page, signedIn: () => boolean) {
  // No hub in the tests: the live bell retries in the background, HTTP works.
  await page.route('**/Notification/hub/**', (route) =>
    route.fulfill({ status: 404, body: '' }),
  );
  let items = [PUBLIC_NOTIFICATION, USER_NOTIFICATION];
  await page.route('**/Notification/public', (route) =>
    json(route, 200, [PUBLIC_NOTIFICATION]),
  );
  await page.route('**/Notification/unread-count', (route) =>
    json(route, 200, { count: items.filter((n) => !n.read).length }),
  );
  await page.route(/\/Notification\/[^/]+\/read$/, (route) => {
    const id = new URL(route.request().url()).pathname.split('/').at(-2);
    items = items.map((n) => (n.id === id ? { ...n, read: true } : n));
    return route.fulfill({ status: 204 });
  });
  await page.route(/\/Notification(\?.*)?$/, (route) => {
    if (!signedIn()) return json(route, 401, null);
    return json(route, 200, { items, nextCursor: null });
  });
}
