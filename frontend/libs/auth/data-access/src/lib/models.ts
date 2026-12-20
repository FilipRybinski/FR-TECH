import type {
  IdentityDto,
  SignInStepDto,
} from '@myapp/shared/util-api-contracts/identity/types';

/** Answer of a sign-in: signed in, or one more step without cookies. */
export type SignInResult =
  | { kind: 'signedIn'; identity: IdentityDto }
  | { kind: 'step'; step: SignInStepDto };

export type AuthStatus = 'unknown' | 'authenticated' | 'anonymous';

/** Answer of the disable-request check (D1, W1-W5): which delay this browser would get. */
export interface TwoFactorDisableCheck {
  /** This browser is trusted for the account and the account has a password: with the password the wait is 72 hours. */
  trustedBrowser: boolean;
  /** The account has a password to prove the short delay with. */
  passwordRequired: boolean;
}

/** Answer of the reset link check: the account has a second step, so the page shows "Krok 1 z 2" upfront. */
export interface ResetPasswordCheck {
  twoFactorRequired: boolean;
}
