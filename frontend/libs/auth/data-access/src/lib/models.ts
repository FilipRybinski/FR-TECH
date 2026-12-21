import type {
  IdentityDto,
  SignInStepDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';

/** Answer of a sign-in: signed in, or one more step without cookies. */
export type SignInResult =
  | { kind: 'signedIn'; identity: IdentityDto }
  | { kind: 'step'; step: SignInStepDto };

export type AuthStatus = 'unknown' | 'authenticated' | 'anonymous';
