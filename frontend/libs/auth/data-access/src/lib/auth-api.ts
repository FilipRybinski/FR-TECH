import { HttpClient, type HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { API_BASE_URL, apiUrl, errorToast } from '@myapp/shared/util-config';
import type {
  AccountActionDto,
  IdentityDto,
  PreferencesDto,
  RequestEmailCode,
  ResetPassword,
  SignIn,
  SignInTwoFactor,
  SignInWithEmailCode,
  SignUp,
  UpdatePreferences,
} from '@myapp/shared/util-api-contracts/identity/types';
import {
  zAccountActionDto,
  zEmailChangedDto,
  zIdentityDto,
  zPreferencesDto,
  zSignInStepDto,
  zUnsubscribedDto,
} from '@myapp/shared/util-api-contracts/identity/zod';
import { firstValueFrom } from 'rxjs';
import * as z from 'zod/mini';

import type { SignInResult } from './models';

/**
 * Forms show their 4xx errors (wrong password, taken e-mail, expired link)
 * themselves; the global snackbar only covers network and server errors.
 */
const FORM_ERRORS: HttpContext = errorToast('unexpected');
/** Background requests: a failure just means "signed out". */
const SILENT: HttpContext = errorToast('none');

/**
 * HTTP client of the Identity service (through the Gateway). Returns promises
 * (TanStack Query works with them) and validates every response with Zod.
 * Contract: SPEC § 4.7.1.
 */
@Service()
export class AuthApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  /**
   * Signs in; the backend sets the HttpOnly cookies `token` (15 min) and
   * `refresh_token` (session, or 30 days with `rememberMe`). 403
   * EmailNotConfirmed for new accounts, 429 TOO_MANY_ATTEMPTS after 5 failures.
   * With 2FA, or for a deactivated account, the answer is the next step and
   * no cookie is set.
   */
  async signIn(request: SignIn): Promise<SignInResult> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/SignIn'), request, {
        context: FORM_ERRORS,
      }),
    );
    return toSignInResult(body);
  }

  /**
   * Asks for a six-digit code by e-mail. Always 204: the answer is the same
   * whether or not the account exists (nothing to learn from it). 429 from the
   * Gateway means too many requests (Retry-After); the form shows it itself.
   */
  async requestSignInCode(request: RequestEmailCode): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/SignIn/Code/Request'),
        request,
        {
          context: SILENT,
        },
      ),
    );
  }

  /**
   * Signs in with the code from the e-mail (sets the cookies like a password
   * sign-in). 400 INVALID_SIGN_IN_CODE: wrong, expired or used code.
   */
  async signInWithCode(request: SignInWithEmailCode): Promise<SignInResult> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/SignIn/Code'), request, {
        context: FORM_ERRORS,
      }),
    );
    return toSignInResult(body);
  }

  /** Second step with the code of the app or a recovery code (D-U5). */
  async signInTwoFactor(request: SignInTwoFactor): Promise<SignInResult> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/SignIn/TwoFactor'), request, {
        context: FORM_ERRORS,
      }),
    );
    return toSignInResult(body);
  }

  /** "Aktywuj konto" / "Przywróć konto" after the sign-in (D-U8); sets the cookies. */
  async reactivateAccount(reactivation: string): Promise<IdentityDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/ReactivateAccount'),
        { reactivation },
        { context: FORM_ERRORS },
      ),
    );
    return zIdentityDto.parse(body);
  }

  /** Link from the new mailbox (D-U3); the new address. */
  async confirmEmailChange(token: string): Promise<string> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/ConfirmEmailChange'),
        { token },
        { context: FORM_ERRORS },
      ),
    );
    return zEmailChangedDto.parse(body).email;
  }

  /** Link confirming deactivation or deletion of an account without a password (D-U8). */
  async confirmAccountAction(token: string): Promise<AccountActionDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/ConfirmAccountAction'),
        { token },
        { context: FORM_ERRORS },
      ),
    );
    return zAccountActionDto.parse(body);
  }

  async googleAvailable(): Promise<boolean> {
    try {
      return (
        (await firstValueFrom(
          this.http.get<boolean>(this.url('Identity/Google/Available'), {
            context: SILENT,
          }),
        )) === true
      );
    } catch {
      return false;
    }
  }

  /** Creates an account. Does not sign in; the backend sends a confirmation e-mail. */
  async signUp(request: SignUp): Promise<IdentityDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/SignUp'), request, {
        context: FORM_ERRORS,
      }),
    );
    return zIdentityDto.parse(body);
  }

  /**
   * Saves changed preferences and returns all of them. Silent: the caller
   * rolls back and shows its own "Nie udało się zapisać".
   */
  async updatePreferences(request: UpdatePreferences): Promise<PreferencesDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/UpdatePreferences'), request, {
        context: SILENT,
      }),
    );
    return zPreferencesDto.parse(body);
  }

  /**
   * Turns off notification e-mails from the e-mail link (no sign-in needed;
   * repeating it succeeds too). 400 InvalidAccountLink has its own screen.
   */
  async unsubscribe(token: string): Promise<string> {
    const body = await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/Unsubscribe'),
        { token },
        { context: FORM_ERRORS },
      ),
    );
    return zUnsubscribedDto.parse(body).maskedEmail;
  }

  /** The signed-in user, or null when there is no valid session. */
  async isAuthorized(): Promise<IdentityDto | null> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Identity/IsAuthorized'), {
        context: SILENT,
      }),
    );
    return z.nullable(zIdentityDto).parse(body ?? null);
  }

  /**
   * Renews the session from the `refresh_token` cookie (new cookies). Throws on
   * 401 SESSION_EXPIRED (sign in again) and 403 ACCOUNT_BLOCKED.
   */
  async refresh(): Promise<IdentityDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/Refresh'), null, {
        context: SILENT,
      }),
    );
    return zIdentityDto.parse(body);
  }

  /** Signs out on this device (works with an expired session too). */
  async logout(): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/Logout'), null, {
        context: SILENT,
      }),
    );
  }

  /** Confirms the address from the e-mail link. 400 InvalidAccountLink when expired or used. */
  async confirmEmail(token: string): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(
        this.url('Identity/ConfirmEmail'),
        { token },
        { context: FORM_ERRORS },
      ),
    );
  }

  /** New confirmation link. Always 204 (does not reveal whether the account exists). */
  async resendConfirmationEmail(email: string): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/ResendConfirmationEmail'), {
        email,
      }),
    );
  }

  /** Password reset link. Always 204 (does not reveal whether the account exists). */
  async forgotPassword(email: string): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/ForgotPassword'), { email }),
    );
  }

  /** Sets a new password from the e-mail link. 400 InvalidAccountLink when expired or used. */
  async resetPassword(request: ResetPassword): Promise<void> {
    await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/ResetPassword'), request, {
        context: FORM_ERRORS,
      }),
    );
  }

  /**
   * True for requests to the backend (the Gateway: Identity, Notification...),
   * which need the session cookie. Used by the credentials interceptor.
   */
  isApiRequest(url: string): boolean {
    if (this.baseUrl) return url.startsWith(this.url(''));
    // Same origin: relative URLs of the gateway services.
    return /^\/(Identity|Notification|FeatureFlags)\//.test(url);
  }

  private url(path: string): string {
    return apiUrl(this.baseUrl, path);
  }
}

/** A body with a step `code` is the next step; anything else must be the user. */
function toSignInResult(body: unknown): SignInResult {
  const step = zSignInStepDto.safeParse(body);
  return step.success
    ? { kind: 'step', step: step.data }
    : { kind: 'signedIn', identity: zIdentityDto.parse(body) };
}
