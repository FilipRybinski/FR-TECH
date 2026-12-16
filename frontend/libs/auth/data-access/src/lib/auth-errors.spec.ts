import { HttpErrorResponse } from '@angular/common/http';
import {
  isInvalidAccountLink,
  isTermsChanged,
  toAuthError,
  toTwoFactorDisableFailure,
} from './auth-errors';

const badRequest = (error: unknown) =>
  new HttpErrorResponse({ status: 400, error });

describe('toAuthError', () => {
  it('maps invalid credentials', () => {
    const result = toAuthError(
      badRequest({ code: 'InvalidCredentials', reason: 'Invalid Credentials' }),
    );
    expect(result).toEqual({ code: 'invalidCredentials', fields: {} });
  });

  it('maps validation errors to field codes', () => {
    const result = toAuthError(
      badRequest({
        errors: {
          Email: ['This email is already in use'],
          Password: ['The password is too short.'],
        },
      }),
    );
    expect(result).toEqual({
      code: null,
      fields: {
        email: 'emailTaken',
        password: 'invalid',
      },
    });
  });

  it('maps the new validation format (codes, camelCase fields)', () => {
    const result = toAuthError(
      badRequest({
        code: 'VALIDATION_FAILED',
        reason: 'Popraw zaznaczone pola.',
        errors: {
          email: [{ code: 'EMAIL_TAKEN', message: 'Zajęty.', params: {} }],
          password: [
            { code: 'PASSWORD_NEEDS_DIGIT', message: '…', params: {} },
          ],
          acceptTerms: [
            { code: 'TERMS_NOT_ACCEPTED', message: '…', params: {} },
          ],
        },
      }),
    );
    expect(result).toEqual({
      code: null,
      fields: {
        email: 'emailTaken',
        password: 'invalid',
        acceptTerms: 'invalid',
      },
    });
  });

  it('marks server and network errors as unexpected (shown in the snackbar)', () => {
    expect(toAuthError(new HttpErrorResponse({ status: 500 })).code).toBe(
      'unexpected',
    );
    expect(toAuthError(new HttpErrorResponse({ status: 0 })).code).toBe(
      'unexpected',
    );
    expect(toAuthError(new Error('boom')).code).toBe('generic');
    expect(toAuthError(badRequest({ code: 'Other' })).code).toBe('generic');
  });

  it('recognises the changed Terms (409 TERMS_CHANGED)', () => {
    const changed = new HttpErrorResponse({
      status: 409,
      error: { code: 'TERMS_CHANGED', reason: 'x' },
    });
    expect(isTermsChanged(changed)).toBe(true);
    expect(isTermsChanged(new HttpErrorResponse({ status: 409 }))).toBe(false);
    expect(isTermsChanged(new HttpErrorResponse({ status: 400 }))).toBe(false);
  });

  it('maps a blocked account with its end and reason', () => {
    const result = toAuthError(
      new HttpErrorResponse({
        status: 403,
        error: {
          code: 'ACCOUNT_BLOCKED',
          reason: 'Twoje konto jest zablokowane.',
          blockedUntil: '2026-12-20T12:00:00Z',
          blockReason: 'Spam',
        },
      }),
    );
    expect(result).toEqual({
      code: 'accountBlocked',
      fields: {},
      block: { until: '2026-12-20T12:00:00Z', reason: 'Spam' },
    });
  });

  it('maps an indefinite block without a shown reason', () => {
    const result = toAuthError(
      new HttpErrorResponse({
        status: 403,
        error: {
          code: 'ACCOUNT_BLOCKED',
          reason: 'x',
          blockedUntil: null,
          blockReason: null,
        },
      }),
    );
    expect(result.block).toEqual({ until: null, reason: null });
  });

  it('recognises an invalid account link', () => {
    expect(
      isInvalidAccountLink(badRequest({ code: 'InvalidAccountLink' })),
    ).toBe(true);
    expect(isInvalidAccountLink(badRequest({ code: 'Other' }))).toBe(false);
    expect(isInvalidAccountLink(new Error('x'))).toBe(false);
  });
});

describe('toTwoFactorDisableFailure', () => {
  const failure = (status: number, code?: string) =>
    toTwoFactorDisableFailure(
      new HttpErrorResponse({ status, error: code ? { code } : null }),
    );

  it('maps the delayed switch-off codes to one reason each', () => {
    expect(failure(400, 'INVALID_ACCOUNT_LINK')).toBe('invalidLink');
    expect(failure(400, 'INVALID_PASSWORD')).toBe('invalidPassword');
    expect(failure(429, 'TWO_FACTOR_DISABLE_COOLDOWN')).toBe('cooldown');
    expect(failure(429, 'TOO_MANY_ATTEMPTS')).toBe('tooManyAttempts');
    expect(failure(503, 'TWO_FACTOR_DISABLE_UNAVAILABLE')).toBe('unavailable');
  });

  it('falls back to generic', () => {
    expect(failure(500)).toBe('generic');
    expect(toTwoFactorDisableFailure(new Error('x'))).toBe('generic');
  });
});
