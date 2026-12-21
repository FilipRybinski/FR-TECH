import type { Page, Route } from '@playwright/test';
import type {
  AccountActionDto,
  AccountDto,
  DashboardLayoutDto,
  EmailChangedDto,
  IdentityDto,
  PreferencesDto,
  RecoveryCodesDto,
  RevokedSessionsDto,
  SessionDto,
  SignInStepDto,
  TrustedBrowserDto,
  TwoFactorDisablePendingDto,
  TwoFactorSetupDto,
  UnsubscribedDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import type { FeatureFlagsConfiguration } from '@fr-tech/shared/util-api-contracts/featureflags/types';
import type { NotificationDto } from '@fr-tech/shared/util-api-contracts/notification/types';
import * as z from 'zod/mini';

/** Body of POST /Identity/SignIn, validated like a real backend would. */
const signInBodySchema = z.object({
  email: z.string(),
  password: z.string(),
  rememberMe: z.optional(z.boolean()),
});

/** Bodies of POST /Identity/SignIn/Code/Request and /Identity/SignIn/Code. */
const codeRequestSchema = z.object({ email: z.string() });
const codeSignInSchema = z.object({
  email: z.string(),
  code: z.string(),
  rememberMe: z.optional(z.boolean()),
});

/** Body of PUT /Identity/Dashboard. */
const tileSchema = z.object({
  module: z.string(),
  x: z.number(),
  y: z.number(),
  w: z.number(),
  h: z.number(),
});
const dashboardBodySchema = z.object({
  version: z.number(),
  desktop: z.array(tileSchema),
  mobile: z.nullable(z.array(tileSchema)),
});

export const TEST_USER: IdentityDto = {
  id: '7d1f6c1e-0000-4000-8000-000000000001',
  email: 'ala@example.pl',
  preferences: {
    theme: 'dark',
    language: 'pl',
    emailNotifications: true,
    textScale: 'md',
  },
  role: 'User',
  deniedModules: [],
  googleLinked: false,
  hasPassword: true,
  twoFactorEnabled: false,
  isNewAccount: false,
};

/** Tokens the e-mail link pages accept; anything else is InvalidAccountLink. */
export const VALID_TOKEN = 'valid-token';

const invalidLink = { code: 'InvalidAccountLink', reason: 'Link wygasł.' };

export const TEST_PASSWORD = 'haslo1234';

const DISABLE_PENDING: TwoFactorDisablePendingDto = {
  id: '7d1f6c1e-0000-4000-8000-0000000000d1',
  mode: 'trusted',
  requestedAt: '2026-12-16T10:00:00Z',
  deadlineAt: '2026-12-19T10:00:00Z',
};

const TRUSTED_BROWSERS: TrustedBrowserDto[] = [
  {
    id: '7d1f6c1e-0000-4000-8000-0000000000e1',
    label: 'Chrome na Windows',
    trustedAt: '2026-12-01T10:00:00Z',
    lastUsedAt: '2026-12-15T10:00:00Z',
    expiresAt: '2027-01-01T10:00:00Z',
    current: true,
  },
  {
    id: '7d1f6c1e-0000-4000-8000-0000000000e2',
    label: 'Safari na macOS',
    trustedAt: '2026-12-02T10:00:00Z',
    lastUsedAt: '2026-12-10T10:00:00Z',
    expiresAt: '2027-01-01T10:00:00Z',
    current: false,
  },
];

interface MockOptions {
  /** Signed in already when the app starts. */
  signedIn?: boolean;
  /** Response of POST /Identity/SignUp (default: 204, the same for every address). */
  signUp?: { status: number; body: unknown };
  /** Status of POST /Identity/UpdatePreferences (default: 200). */
  updatePreferencesStatus?: number;
  /** The notification inbox (GET /Notification/inbox) has no messages. */
  emptyInbox?: boolean;
  /** The account was just made by a code: no password, `isNewAccount` on (the welcome hint). */
  newAccount?: boolean;
  /** Two-step verification is on for the account from the start. */
  twoFactorEnabled?: boolean;
  /** A request to turn two-step verification off is waiting from the start. */
  disablePending?: boolean;
  /** The browser of the "no second step" link is trusted for the account (a8 vs a8u); default true. */
  disableTrustedBrowser?: boolean;
  /** Flags of GET /FeatureFlags/GetFeatureFlags that are not on (default: everything on). */
  featureFlags?: Partial<FeatureFlagsConfiguration>;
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
  let identity: IdentityDto = {
    ...TEST_USER,
    twoFactorEnabled: options.twoFactorEnabled ?? false,
    hasPassword: !options.newAccount,
    isNewAccount: options.newAccount ?? false,
  };
  let disablePending: TwoFactorDisablePendingDto | null = options.disablePending
    ? { ...DISABLE_PENDING }
    : null;
  let trustedBrowsers: TrustedBrowserDto[] = [...TRUSTED_BROWSERS];
  let password = TEST_PASSWORD;
  let pendingEmail: string | null = null;
  let accountState: 'active' | 'deactivated' | 'deleted' = 'active';
  const deletionAt = '2027-01-07T10:00:00Z';
  const createdAt = '2026-12-01T10:00:00Z';
  const session: SessionDto = {
    id: '7d1f6c1e-0000-4000-8000-0000000000c1',
    current: true,
    browser: 'Chromium',
    os: 'Windows',
    method: 'password',
    device: 'desktop',
    ipMasked: '192.168.x.x',
    createdAt,
    lastSeenAt: createdAt,
  };
  let sessions = [
    session,
    {
      ...session,
      id: '7d1f6c1e-0000-4000-8000-0000000000c2',
      current: false,
      browser: 'Firefox',
    },
  ];
  const recoveryCodes = ['ABCD-EFGH', 'JKLM-NPQR'];
  const credential = z.object({ password: z.string() });
  const activation = z.object({ reactivation: z.string() });
  const secondStep = z.object({
    challenge: z.string(),
    code: z.optional(z.string()),
    recoveryCode: z.optional(z.string()),
  });
  const wrongPassword = (route: Route) =>
    json(route, 400, { code: 'INVALID_PASSWORD' });

  await page.route('**/Identity/Account', (route) =>
    json(route, 200, {
      id: identity.id,
      email: identity.email,
      createdAt,
      emailConfirmedAt: createdAt,
      hasPassword: identity.hasPassword,
      pendingEmail,
      twoFactorEnabled: identity.twoFactorEnabled,
      recoveryCodesLeft: identity.twoFactorEnabled ? recoveryCodes.length : 0,
      google: { linked: identity.googleLinked, email: null },
      twoFactorDisable: disablePending,
    } satisfies AccountDto),
  );
  await page.route('**/Identity/Google/Available', (route) =>
    json(route, 200, true),
  );
  await page.route('**/Identity/ChangePassword', (route) => {
    const body = z
      .object({ currentPassword: z.string(), newPassword: z.string() })
      .parse(route.request().postDataJSON());
    if (body.currentPassword !== password) return wrongPassword(route);
    password = body.newPassword;
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/RequestEmailChange', (route) => {
    const body = z
      .object({ newEmail: z.string() })
      .parse(route.request().postDataJSON());
    pendingEmail = body.newEmail;
    return route.fulfill({ status: 204 });
  });
  for (const path of [
    'SendSetPasswordLink',
    'ResendEmailChange',
    'Google/Unlink',
  ]) {
    await page.route(`**/Identity/${path}`, (route) =>
      route.fulfill({ status: 204 }),
    );
  }
  await page.route('**/Identity/CancelEmailChange', (route) => {
    pendingEmail = null;
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/ConfirmEmailChange', (route) => {
    const body = tokenBodySchema.parse(route.request().postDataJSON());
    if (body.token !== VALID_TOKEN || pendingEmail === null)
      return json(route, 400, invalidLink);
    identity = { ...identity, email: pendingEmail };
    pendingEmail = null;
    return json(route, 200, {
      email: identity.email,
    } satisfies EmailChangedDto);
  });
  await page.route('**/Identity/TwoFactor/Setup', (route) => {
    if (credential.parse(route.request().postDataJSON()).password !== password)
      return wrongPassword(route);
    const secret = 'JBSWY3DPEHPK3PXP';
    return json(route, 200, {
      secret,
      otpauthUri: `otpauth://totp/FR-TECH?secret=${secret}`,
    } satisfies TwoFactorSetupDto);
  });
  await page.route('**/Identity/TwoFactor/Enable', (route) => {
    const body = z
      .object({ code: z.string() })
      .parse(route.request().postDataJSON());
    if (body.code !== '123456')
      return json(route, 400, { code: 'INVALID_TWO_FACTOR_CODE' });
    identity = { ...identity, twoFactorEnabled: true };
    return json(route, 200, { recoveryCodes } satisfies RecoveryCodesDto);
  });
  await page.route('**/Identity/TwoFactor/Disable', (route) => {
    if (credential.parse(route.request().postDataJSON()).password !== password)
      return wrongPassword(route);
    identity = { ...identity, twoFactorEnabled: false };
    return route.fulfill({ status: 204 });
  });
  // New recovery codes need the password and a code (KON-05); the (synthetic) code of the mock is 123456.
  await page.route('**/Identity/TwoFactor/RecoveryCodes', (route) => {
    const body = z
      .object({ password: z.string(), code: z.nullish(z.string()) })
      .parse(route.request().postDataJSON());
    if (body.password !== password) return wrongPassword(route);
    return body.code === '123456'
      ? json(route, 200, { recoveryCodes } satisfies RecoveryCodesDto)
      : json(route, 400, {
          code: 'INVALID_TWO_FACTOR_CODE',
          reason: 'Nieprawidłowy kod.',
        });
  });
  // Delayed switch-off of two-step verification (D1): link by e-mail, request, cancel, "To nie ja".
  await page.route('**/Identity/TwoFactor/DisableRequest/Link', (route) =>
    route.fulfill({ status: 204 }),
  );
  await page.route('**/Identity/TwoFactor/DisableRequest/Check', (route) =>
    tokenBodySchema.parse(route.request().postDataJSON()).token === VALID_TOKEN
      ? json(route, 200, {
          state: disablePending ? 'pending' : 'ask',
          trustedBrowser: options.disableTrustedBrowser ?? true,
          passwordRequired: true,
          pending: disablePending,
          maskedEmail: null,
        })
      : json(route, 400, { code: 'INVALID_ACCOUNT_LINK' }),
  );
  // Cancel through the link of the mail (a8c) and the optional administrator address (a8 / a8u / c5n).
  await page.route('**/Identity/TwoFactor/DisableRequest/Cancel', (route) => {
    if (
      tokenBodySchema.parse(route.request().postDataJSON()).token !==
      VALID_TOKEN
    )
      return json(route, 400, { code: 'INVALID_ACCOUNT_LINK' });
    disablePending = null;
    return json(route, 200, {
      state: 'cancelled',
      trustedBrowser: true,
      passwordRequired: true,
      pending: null,
      maskedEmail: null,
    });
  });
  await page.route('**/Identity/Contact/Admin', (route) =>
    json(route, 200, { email: '' }),
  );
  await page.route('**/Identity/TwoFactor/DisableRequest', (route) => {
    const method = route.request().method();
    if (method === 'GET')
      return json(route, 200, { pending: disablePending, maskedEmail: null });
    if (method === 'DELETE') {
      disablePending = null;
      return route.fulfill({ status: 204 });
    }
    const body = z
      .object({ token: z.string(), password: z.optional(z.string()) })
      .parse(route.request().postDataJSON());
    if (body.token !== VALID_TOKEN)
      return json(route, 400, { code: 'INVALID_ACCOUNT_LINK' });
    if (body.password !== undefined && body.password !== password)
      return json(route, 400, { code: 'INVALID_PASSWORD' });
    disablePending = {
      ...DISABLE_PENDING,
      mode: body.password === undefined ? 'untrusted' : 'trusted',
    };
    return json(route, 200, { pending: disablePending, maskedEmail: null });
  });
  await page.route(
    '**/Identity/TwoFactor/DisableRequest/NotMe/Check',
    (route) =>
      tokenBodySchema.parse(route.request().postDataJSON()).token ===
      VALID_TOKEN
        ? json(route, 200, { expiresAt: '2026-12-30T10:00:00Z' })
        : json(route, 400, { code: 'INVALID_ACCOUNT_LINK' }),
  );
  await page.route('**/Identity/TwoFactor/DisableRequest/NotMe', (route) => {
    if (
      tokenBodySchema.parse(route.request().postDataJSON()).token !==
      VALID_TOKEN
    )
      return json(route, 400, { code: 'INVALID_ACCOUNT_LINK' });
    disablePending = null;
    trustedBrowsers = [];
    signedIn = false;
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/TwoFactor/TrustedBrowsers', (route) =>
    json(route, 200, trustedBrowsers),
  );
  await page.route('**/Identity/TwoFactor/TrustedBrowsers/*', (route) => {
    const id = new URL(route.request().url()).pathname.split('/').pop();
    trustedBrowsers = trustedBrowsers.filter((item) => item.id !== id);
    return route.fulfill({ status: 204 });
  });
  await page.route(
    '**/Identity/TwoFactor/TrustedBrowsers/RemoveAll',
    (route) => {
      trustedBrowsers = [];
      return route.fulfill({ status: 204 });
    },
  );
  await page.route('**/Identity/Sessions', (route) =>
    json(route, 200, sessions),
  );
  await page.route('**/Identity/Sessions/*', (route) => {
    const id = new URL(route.request().url()).pathname.split('/').pop();
    if (id === 'RevokeOthers') {
      const revoked = sessions.filter((device) => !device.current).length;
      sessions = sessions.filter((device) => device.current);
      return json(route, 200, { revoked } satisfies RevokedSessionsDto);
    }
    if (id === session.id)
      return json(route, 400, { code: 'CANNOT_REVOKE_CURRENT' });
    sessions = sessions.filter((device) => device.id !== id);
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/DeactivateAccount', (route) => {
    if (credential.parse(route.request().postDataJSON()).password !== password)
      return wrongPassword(route);
    signedIn = false;
    accountState = 'deactivated';
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/DeleteAccount', (route) => {
    z.object({ confirmation: z.string() }).parse(
      route.request().postDataJSON(),
    );
    signedIn = false;
    accountState = 'deleted';
    return json(route, 200, {
      action: 'delete',
      deletionAt,
    } satisfies AccountActionDto);
  });
  await page.route('**/Identity/ConfirmAccountAction', (route) => {
    if (
      tokenBodySchema.parse(route.request().postDataJSON()).token !==
      VALID_TOKEN
    )
      return json(route, 400, invalidLink);
    signedIn = false;
    accountState = 'deactivated';
    return json(route, 200, {
      action: 'deactivate',
      deletionAt: null,
    } satisfies AccountActionDto);
  });
  await page.route('**/Identity/ReactivateAccount', (route) => {
    if (
      activation.parse(route.request().postDataJSON()).reactivation !==
      VALID_TOKEN
    )
      return json(route, 400, invalidLink);
    signedIn = true;
    accountState = 'active';
    return json(route, 200, identity);
  });
  await page.route('**/Identity/SignIn/TwoFactor', (route) => {
    const body = secondStep.parse(route.request().postDataJSON());
    if (
      body.challenge !== VALID_TOKEN ||
      !['123456', ...recoveryCodes].includes(
        (body.code ?? body.recoveryCode ?? '').toUpperCase(),
      )
    )
      return json(route, 400, { code: 'INVALID_TWO_FACTOR_CODE' });
    signedIn = true;
    return json(route, 200, identity);
  });

  await page.route('**/FeatureFlags/GetFeatureFlags', (route) =>
    json(route, 200, {
      dashboard: true,
      management: true,
      photoDrop: true,
      ...options.featureFlags,
    } satisfies FeatureFlagsConfiguration),
  );

  await page.route('**/Identity/IsAuthorized', (route) =>
    json(route, 200, signedIn ? identity : null),
  );

  // Dashboard layout (B-D1): starts empty; PUT bumps the version.
  let layout: DashboardLayoutDto = {
    version: 0,
    desktop: [],
    mobile: null,
    updatedAt: null,
  };
  await page.route('**/Identity/Dashboard', (route) => {
    if (route.request().method() === 'PUT') {
      const body = dashboardBodySchema.parse(route.request().postDataJSON());
      layout = {
        version: layout.version + 1,
        desktop: body.desktop,
        mobile: body.mobile,
        updatedAt: '2026-12-08T10:00:00Z',
      };
    }
    return json(route, 200, layout);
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
    if (body.email === identity.email && body.password === password) {
      if (accountState !== 'active') {
        return json(route, 200, {
          code:
            accountState === 'deleted'
              ? 'ACCOUNT_PENDING_DELETION'
              : 'ACCOUNT_DEACTIVATED',
          challenge: null,
          reactivation: VALID_TOKEN,
          deletionAt: accountState === 'deleted' ? deletionAt : null,
        } satisfies SignInStepDto);
      }
      if (identity.twoFactorEnabled) {
        return json(route, 200, {
          code: 'TWO_FACTOR_REQUIRED',
          challenge: VALID_TOKEN,
          reactivation: null,
          deletionAt: null,
        } satisfies SignInStepDto);
      }
      signedIn = true;
      return json(route, 200, identity);
    }
    return json(route, 400, {
      code: 'InvalidCredentials',
      reason: 'Invalid Credentials',
    });
  });
  // Sign-in with a code from e-mail: the request is always 204 (the backend
  // never says whether the account exists); the one valid code is CODE.
  await page.route('**/Identity/SignIn/Code/Request', (route) => {
    const body = codeRequestSchema.parse(route.request().postDataJSON());
    if (body.email === LOCKED_EMAIL) {
      return route.fulfill({
        status: 429,
        contentType: 'application/json',
        headers: { 'Retry-After': '60' },
        body: JSON.stringify({
          code: 'TOO_MANY_ATTEMPTS',
          reason: 'Za dużo prób.',
          retryAfterSeconds: 60,
        }),
      });
    }
    return route.fulfill({ status: 204 });
  });
  await page.route('**/Identity/SignIn/Code', (route) => {
    const body = codeSignInSchema.parse(route.request().postDataJSON());
    if (body.email !== identity.email || body.code !== SIGN_IN_CODE)
      return json(route, 400, { code: 'INVALID_SIGN_IN_CODE' });
    if (identity.twoFactorEnabled) {
      return json(route, 200, {
        code: 'TWO_FACTOR_REQUIRED',
        challenge: VALID_TOKEN,
        reactivation: null,
        deletionAt: null,
      } satisfies SignInStepDto);
    }
    signedIn = true;
    return json(route, 200, identity);
  });
  // Registration by link: the request is always 204, the account is made by the link.
  await page.route('**/Identity/SignUp', (route) => {
    signUpBodySchema.parse(route.request().postDataJSON());
    const response = options.signUp ?? { status: 204, body: null };
    return response.status === 204
      ? route.fulfill({ status: 204 })
      : json(route, response.status, response.body);
  });
  await page.route('**/Identity/SignUp/Complete', (route) => {
    const body = completeSignUpBodySchema.parse(route.request().postDataJSON());
    if (body.token === TERMS_CHANGED_TOKEN)
      return json(route, 409, {
        code: 'TERMS_CHANGED',
        reason: 'Zmiana regulaminu.',
      });
    return body.token === VALID_TOKEN && body.acceptTerms
      ? route.fulfill({ status: 204 })
      : json(route, 400, invalidLink);
  });
  // Refresh token: valid while signed in, otherwise SESSION_EXPIRED.
  await page.route('**/Identity/Refresh', (route) =>
    signedIn
      ? json(route, 200, identity)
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
  for (const path of ['ForgotPassword']) {
    await page.route(`**/Identity/${path}`, (route) =>
      route.fulfill({ status: 204 }),
    );
  }
  for (const path of ['ResetPassword']) {
    await page.route(`**/Identity/${path}`, (route) => {
      const body = tokenBodySchema.parse(route.request().postDataJSON());
      if (body.token === TWO_FACTOR_TOKEN) {
        // An account with two-step verification: a code is needed, and nothing changes without it (KON-R02).
        const { code } = z
          .object({ code: z.nullish(z.string()) })
          .parse(route.request().postDataJSON());
        if (!code)
          return json(route, 400, {
            code: 'TWO_FACTOR_REQUIRED',
            reason: 'Wymagany jest kod.',
          });
        return code === TWO_FACTOR_CODE
          ? route.fulfill({ status: 204 })
          : json(route, 400, {
              code: 'INVALID_TWO_FACTOR_CODE',
              reason: 'Nieprawidłowy kod.',
            });
      }
      return body.token === VALID_TOKEN
        ? route.fulfill({ status: 204 })
        : json(route, 400, invalidLink);
    });
  }
  // Read-only link check: the same answer shape for every link that does not work.
  await page.route('**/Identity/ResetPassword/Check', (route) => {
    const body = tokenBodySchema.parse(route.request().postDataJSON());
    return body.token === VALID_TOKEN || body.token === TWO_FACTOR_TOKEN
      ? json(route, 200, { twoFactorRequired: body.token === TWO_FACTOR_TOKEN })
      : json(route, 400, invalidLink);
  });
  await page.route('**/Identity/Unsubscribe', (route) => {
    const body = tokenBodySchema.parse(route.request().postDataJSON());
    return body.token === VALID_TOKEN
      ? json(route, 200, {
          maskedEmail: 'a•••@example.pl',
        } satisfies UnsubscribedDto)
      : json(route, 400, invalidLink);
  });
  await page.route('**/Identity/UpdatePreferences', (route) => {
    const status = options.updatePreferencesStatus ?? 200;
    if (status !== 200) return json(route, status, null);
    const changes = preferencesBodySchema.parse(route.request().postDataJSON());
    return json(route, 200, {
      ...TEST_USER.preferences,
      ...changes,
    } satisfies PreferencesDto);
  });
  await mockNotifications(page, () => signedIn, options.emptyInbox ?? false);
}

/** The one e-mail code the mock accepts. */
export const SIGN_IN_CODE = '123456';
/** Link whose Terms version is no longer the current one (SignUp/Complete → 409). */
export const TERMS_CHANGED_TOKEN = 'terms-changed';
/** A reset link of an account with two-step verification, and its (synthetic) code. */
export const TWO_FACTOR_TOKEN = 'two-factor-reset';
export const TWO_FACTOR_CODE = '123456';

/** E-mail locked after too many failed sign-ins (SignIn → 429 TOO_MANY_ATTEMPTS). */
export const LOCKED_EMAIL = 'zablokowana@example.pl';

const tokenBodySchema = z.object({ token: z.string() });
const signUpBodySchema = z.object({
  email: z.string(),
  language: z.optional(z.string()),
});
const completeSignUpBodySchema = z.object({
  token: z.string(),
  password: z.string(),
  acceptTerms: z.boolean(),
  termsVersion: z.string(),
});
const preferencesBodySchema = z.partial(
  z.object({
    theme: z.enum(['light', 'dark', 'system']),
    language: z.enum(['pl', 'en']),
    emailNotifications: z.boolean(),
    textScale: z.enum(['sm', 'md', 'lg', 'xl']),
  }),
);

const PUBLIC_NOTIFICATION: NotificationDto = {
  id: '0d6a0c1e-0000-4000-8000-000000000001',
  type: 'update',
  audience: 'public',
  label: 'Aktualizacja',
  title: 'Nowa wersja FR-TECH',
  text: 'Dodaliśmy powiadomienia.',
  createdAt: '2026-12-05T08:00:00Z',
  read: false,
  link: null,
};

export const USER_NOTIFICATION: NotificationDto = {
  id: '0d6a0c1e-0000-4000-8000-000000000002',
  type: 'admin',
  audience: 'user',
  label: 'Administrator',
  title: 'Przerwa techniczna w sobotę',
  text: 'Od 22:00 do 23:00.',
  createdAt: '2026-12-05T09:00:00Z',
  read: false,
  link: null,
};

/** An older message from the administrator: only the inbox lists it (the bell shows the newest). */
export const OLDER_ADMIN_NOTIFICATION: NotificationDto = {
  id: '0d6a0c1e-0000-4000-8000-000000000003',
  type: 'admin',
  audience: 'user',
  label: 'Administrator',
  title: 'Wcześniejsze ogłoszenie',
  text: 'Pierwsza linia.\nDruga linia.',
  createdAt: '2026-12-01T09:00:00Z',
  read: false,
  link: null,
};

/** Fakes the Notification API: public list for guests, admin messages for users (and the inbox). */
async function mockNotifications(
  page: Page,
  signedIn: () => boolean,
  emptyInbox: boolean,
) {
  // The live stream retries in the background while the bell works over HTTP.
  await page.route('**/Notification/hub?*', (route) =>
    route.fulfill({ status: 404, body: '' }),
  );
  // Per-account hiding ("Usuń" / "Cofnij"): the lists below skip hidden ids.
  const hidden = new Set<string>();
  let items = [PUBLIC_NOTIFICATION, USER_NOTIFICATION];
  const visible = <T extends { id: string }>(list: T[]) =>
    list.filter((n) => !hidden.has(n.id));
  await page.route('**/Notification/public', (route) =>
    json(route, 200, [PUBLIC_NOTIFICATION]),
  );
  await page.route('**/Notification/unread-count', (route) =>
    json(route, 200, {
      count: visible(items).filter((n) => !n.read).length,
    }),
  );
  // The inbox: administrator messages, newest first (its read state follows the bell's).
  let inbox = emptyInbox ? [] : [USER_NOTIFICATION, OLDER_ADMIN_NOTIFICATION];
  await page.route(/\/Notification\/inbox(\?.*)?$/, (route) => {
    if (!signedIn()) return json(route, 401, null);
    const status = new URL(route.request().url()).searchParams.get('status');
    return json(route, 200, {
      items: visible(inbox).filter((n) => status !== 'unread' || !n.read),
      nextCursor: null,
    });
  });
  await page.route(/\/Notification\/[^/]+\/read$/, (route) => {
    const id = new URL(route.request().url()).pathname.split('/').at(-2);
    items = items.map((n) => (n.id === id ? { ...n, read: true } : n));
    inbox = inbox.map((n) => (n.id === id ? { ...n, read: true } : n));
    return route.fulfill({ status: 204 });
  });
  await page.route(/\/Notification\/[^/]+\/restore$/, (route) => {
    hidden.delete(
      new URL(route.request().url()).pathname.split('/').at(-2) ?? '',
    );
    return route.fulfill({ status: 204 });
  });
  await page.route(/\/Notification\/[^/?]+$/, (route) => {
    if (route.request().method() !== 'DELETE') return route.fallback();
    hidden.add(new URL(route.request().url()).pathname.split('/').at(-1) ?? '');
    return route.fulfill({ status: 204 });
  });
  await page.route(/\/Notification(\?.*)?$/, (route) => {
    if (!signedIn()) return json(route, 401, null);
    return json(route, 200, { items: visible(items), nextCursor: null });
  });
}
