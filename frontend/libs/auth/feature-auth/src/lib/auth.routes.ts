import { inject } from '@angular/core';
import {
  Router,
  type ResolveFn,
  type Route,
  type UrlMatchResult,
  type UrlSegment,
} from '@angular/router';
import { guestGuard, publicGuard } from '@fr-tech/auth/data-access';
import { provideI18nScope, type TitleKey } from '@fr-tech/shared/util-i18n';

import { AuthPage, type AuthMode } from './auth-page/auth-page';
import { AUTH_SCOPE } from './auth-keys';
import { AccountLinkPage } from './account-link/account-link-page';
import { CompleteSignUpPage } from './complete-sign-up/complete-sign-up-page';
import { DisableTwoFactorPage } from './disable-two-factor/disable-two-factor-page';
import { GoogleFailedPage } from './google-failed/google-failed-page';
import { GoogleLinkPage } from './google-link/google-link-page';
import { ForgotPasswordPage } from './forgot-password/forgot-password-page';
import { NotMePage } from './not-me/not-me-page';
import { ResetPasswordPage } from './reset-password/reset-password-page';
import { UnsubscribePage } from './unsubscribe/unsubscribe-page';

const AUTH_MODES: readonly AuthMode[] = ['login', 'register'];

function isAuthMode(path: string): path is AuthMode {
  return AUTH_MODES.some((mode) => mode === path);
}

/**
 * One route for both tabs, so switching the tab keeps the page (and e.g. the
 * e-mail prefilled after registration). The segment is bound to `mode`.
 */
export function authMatcher(segments: UrlSegment[]): UrlMatchResult | null {
  const [first] = segments;
  if (segments.length === 1 && isAuthMode(first.path)) {
    return { consumed: segments, posParams: { mode: first } };
  }
  return null;
}

/** Browser tab title (a translation key) for the current tab. */
const authTitle: ResolveFn<TitleKey> = (route) =>
  route.url[0]?.path === 'register' ? 'titles.register' : 'titles.login';

/**
 * Auth screens. `/complete-sign-up`, `/reset-password` and `/unsubscribe` are the targets of the
 * e-mail links: the backend builds them (AccountLinksConfiguration), so keep
 * the paths in sync with it. They take `?token=` as an input.
 */
export const authRoutes: Route[] = [
  {
    path: '',
    providers: [
      provideI18nScope(AUTH_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    children: [
      {
        matcher: authMatcher,
        canMatch: [guestGuard],
        component: AuthPage,
        title: authTitle,
      },
      {
        path: 'forgot-password',
        canMatch: [guestGuard],
        component: ForgotPasswordPage,
        title: 'titles.forgotPassword',
      },
      {
        // Link from the registration e-mail: the token is in the #fragment (SPEC § 4.4c).
        path: 'complete-sign-up',
        canMatch: [publicGuard],
        component: CompleteSignUpPage,
        title: 'titles.completeSignUp',
      },
      {
        // The old confirmation link (before the three-step registration): a readable return.
        path: 'confirm-email',
        redirectTo: () => inject(Router).parseUrl('/complete-sign-up'),
      },
      {
        path: 'reset-password',
        canMatch: [publicGuard],
        component: ResetPasswordPage,
        title: 'titles.resetPassword',
      },
      {
        path: 'unsubscribe',
        canMatch: [publicGuard],
        component: UnsubscribePage,
        title: 'titles.unsubscribe',
      },
      {
        // Link from the "no second step" e-mail: token in the #fragment.
        path: 'disable-two-factor',
        canMatch: [publicGuard],
        component: DisableTwoFactorPage,
        title: 'titles.disableTwoFactor',
      },
      {
        // "To nie ja" link from security e-mails: token in the #fragment.
        path: 'not-me',
        canMatch: [publicGuard],
        component: NotMePage,
        title: 'titles.notMe',
      },
      {
        // Backend redirect: Google signed in with an address that already has an account (D-U6).
        path: 'link-google',
        canMatch: [publicGuard],
        component: GoogleLinkPage,
        title: 'titles.linkGoogle',
      },
      {
        // Backend redirect: a Google sign-in that did not work (mockup b9).
        path: 'google-failed',
        canMatch: [publicGuard],
        component: GoogleFailedPage,
        title: 'titles.googleFailed',
      },
      {
        // Account settings links (docs/ARCHITECTURE.md § 3.2 D-U3, D-U8).
        path: 'confirm-email-change',
        canMatch: [publicGuard],
        component: AccountLinkPage,
        data: { kind: 'emailChange' },
        title: 'titles.confirmEmailChange',
      },
      {
        path: 'confirm-account-action',
        canMatch: [publicGuard],
        component: AccountLinkPage,
        data: { kind: 'accountAction' },
        title: 'titles.confirmAccountAction',
      },
    ],
  },
];
