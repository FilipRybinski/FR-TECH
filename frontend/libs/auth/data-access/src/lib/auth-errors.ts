import { HttpErrorResponse } from '@angular/common/http';
import {
  apiErrorCode,
  isUnexpectedError,
  toApiError,
} from '@fr-tech/shared/util-config';

import {
  accountBlockedSchema,
  domainErrorSchema,
  validationErrorSchema,
} from './schemas';

/** Form fields the backend can report a validation error for. */
type AuthField = 'email' | 'password' | 'acceptTerms';

/**
 * Error of the whole form (shown above the submit button).
 * `unexpected`: network / server error, already shown in the global snackbar.
 */
type AuthErrorCode =
  | 'invalidCredentials'
  | 'accountBlocked'
  | 'tooManyAttempts'
  | 'unexpected'
  | 'generic';

/** Details of `accountBlocked`: end of the block (ISO, null = indefinitely) and the reason, if shown. */
export interface AccountBlock {
  until: string | null;
  reason: string | null;
}

/** Error of one field: taken e-mail, or a value the backend rejected. */
type AuthFieldErrorCode = 'emailTaken' | 'invalid';

/**
 * An API error as codes; the UI turns them into translated messages.
 * `code` is null when the errors belong to single fields only.
 */
export interface AuthError {
  code: AuthErrorCode | null;
  fields: Partial<Record<AuthField, AuthFieldErrorCode>>;
  /** Only with `accountBlocked`. */
  block?: AccountBlock;
  /** Only with `tooManyAttempts`: seconds until sign-in is allowed again. */
  retryAfter?: number;
}

/** Lockout of the backend when Retry-After is missing (5 min, D-S3). */
const DEFAULT_LOCKOUT_SECONDS = 300;

/** Old backend: English messages. */
const KNOWN_MESSAGES: Readonly<Record<string, AuthFieldErrorCode>> = {
  'this email is already in use': 'emailTaken',
};

/** New backend: field error codes. */
const KNOWN_CODES: Readonly<Record<string, AuthFieldErrorCode>> = {
  EMAIL_TAKEN: 'emailTaken',
};

const AUTH_FIELDS: readonly AuthField[] = ['email', 'password', 'acceptTerms'];

/**
 * Maps an Identity API error to codes:
 * - 400 `{ code, reason }` (domain error, e.g. InvalidCredentials),
 * - 400 ProblemDetails `{ errors: { Email: [...] } }` (validation),
 * - 403 `ACCOUNT_BLOCKED` (blocked by an administrator, with end and reason),
 * - 429 `TOO_MANY_ATTEMPTS` (5 failed sign-ins: locked for Retry-After seconds),
 * - network / 5xx / other 429 to `unexpected` (the snackbar shows them),
 * - any other error to `generic`.
 */
export function toAuthError(error: unknown): AuthError {
  const generic: AuthError = { code: 'generic', fields: {} };
  if (!(error instanceof HttpErrorResponse)) {
    return generic;
  }
  if (error.status === 429 && apiErrorCode(error) === 'TOO_MANY_ATTEMPTS') {
    return {
      code: 'tooManyAttempts',
      fields: {},
      retryAfter: toApiError(error).retryAfter ?? DEFAULT_LOCKOUT_SECONDS,
    };
  }
  if (isUnexpectedError(error)) {
    return { code: 'unexpected', fields: {} };
  }
  const blocked = accountBlock(error);
  if (blocked) {
    return { code: 'accountBlocked', fields: {}, block: blocked };
  }
  if (error.status !== 400) {
    return generic;
  }
  const domain = domainErrorSchema.safeParse(error.error);
  if (domain.success && domain.data.code === 'InvalidCredentials') {
    return { code: 'invalidCredentials', fields: {} };
  }

  const validation = validationErrorSchema.safeParse(error.error);
  if (validation.success) {
    const fields: AuthError['fields'] = {};
    for (const [key, value] of Object.entries(validation.data.errors)) {
      // `Email` (old ProblemDetails) or `email` / `acceptTerms` (new contract).
      const field = AUTH_FIELDS.find(
        (f) => f.toLowerCase() === key.toLowerCase(),
      );
      const first = Array.isArray(value) ? value[0] : value;
      if (field && first !== undefined) {
        fields[field] =
          (typeof first === 'string'
            ? knownCode(first)
            : KNOWN_CODES[first.code]) ?? 'invalid';
      }
    }
    if (Object.keys(fields).length > 0) {
      return { code: null, fields };
    }
  }

  return generic;
}

function knownCode(message: string): AuthFieldErrorCode | undefined {
  return KNOWN_MESSAGES[message.trim().replace(/\.$/, '').toLowerCase()];
}

/** 400 InvalidAccountLink: the e-mail link is wrong, expired or already used. */
export function isInvalidAccountLink(error: unknown): boolean {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 400 &&
    apiErrorCode(error) === 'InvalidAccountLink'
  );
}

/** 400 TWO_FACTOR_REQUIRED: a reset link of an account with two-step verification came without a code; nothing changed. */
export function isTwoFactorRequired(error: unknown): boolean {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 400 &&
    apiErrorCode(error) === 'TWO_FACTOR_REQUIRED'
  );
}

/** 409 TERMS_CHANGED: the Terms text shown is not the current version; nothing was used. */
export function isTermsChanged(error: unknown): boolean {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 409 &&
    apiErrorCode(error) === 'TERMS_CHANGED'
  );
}

/** 403 ACCOUNT_BLOCKED as its details, or null for any other error. */
function accountBlock(error: unknown): AccountBlock | null {
  if (!(error instanceof HttpErrorResponse) || error.status !== 403) {
    return null;
  }
  const parsed = accountBlockedSchema.safeParse(error.error);
  return parsed.success
    ? {
        until: parsed.data.blockedUntil ?? null,
        reason: parsed.data.blockReason ?? null,
      }
    : null;
}

/**
 * Reasons the delayed two-step switch-off answers with (`{ code }` of 400, 429 and 503). The screens
 * show one message each; anything else is `generic`.
 */
export type TwoFactorDisableFailure =
  | 'invalidLink'
  | 'invalidPassword'
  | 'cooldown'
  | 'tooManyAttempts'
  | 'unavailable'
  | 'generic';

export function toTwoFactorDisableFailure(
  error: unknown,
): TwoFactorDisableFailure {
  switch (apiErrorCode(error)) {
    case 'INVALID_ACCOUNT_LINK':
      return 'invalidLink';
    case 'INVALID_PASSWORD':
      return 'invalidPassword';
    case 'TWO_FACTOR_DISABLE_COOLDOWN':
      return 'cooldown';
    case 'TOO_MANY_ATTEMPTS':
      return 'tooManyAttempts';
    case 'TWO_FACTOR_DISABLE_UNAVAILABLE':
      return 'unavailable';
    default:
      return 'generic';
  }
}
