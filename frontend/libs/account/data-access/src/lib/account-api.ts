import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import type {
  AccountDto,
  ChangePasswordRequest,
  ReauthResult,
  ReauthStatus,
  SessionDto,
  TrustedBrowserDto,
  TwoFactorDisablePendingDto,
  TwoFactorSetupDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import {
  zAccountActionDto,
  zAccountDto,
  zReauthCodeSentDto,
  zReauthResult,
  zReauthStatus,
  zRecoveryCodesDto,
  zRevokedSessionsDto,
  zSessionDto,
  zTrustedBrowserDto,
  zTwoFactorDisableStatusDto,
  zTwoFactorSetupDto,
} from '@fr-tech/shared/util-api-contracts/identity/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@fr-tech/shared/util-config';
import { firstValueFrom, map } from 'rxjs';
import * as z from 'zod/mini';

import type { AccountActionOutcome } from './models';

/** A form shows its own 4xx errors under the fields; the snackbar the rest. */
const FORM_ERRORS = errorToast('unexpected');

/**
 * HTTP client of the account settings (`/app/settings`,
 * docs/ARCHITECTURE.md § 3.2). Responses are parsed with Zod.
 */
@Service()
export class AccountApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  async account(): Promise<AccountDto> {
    const body = await firstValueFrom(
      this.http.get<unknown>(this.url('Identity/Account')),
    );
    return zAccountDto.parse(body);
  }

  // ---- password (D-U1, D-U4) ----

  changePassword(request: ChangePasswordRequest): Promise<void> {
    return this.send('Identity/ChangePassword', request);
  }

  /** Account without a password: e-mails a link to set one. */
  sendSetPasswordLink(): Promise<void> {
    return this.send('Identity/SendSetPasswordLink', null);
  }

  // ---- e-mail (D-U3) ----

  /** Needs a current confirmation (`reauth*`): 403 `REAUTH_REQUIRED` / `REAUTH_EXPIRED` without it. */
  requestEmailChange(newEmail: string): Promise<void> {
    return this.send('Identity/RequestEmailChange', { newEmail });
  }

  resendEmailChange(): Promise<void> {
    return this.send('Identity/ResendEmailChange', null);
  }

  cancelEmailChange(): Promise<void> {
    return this.send('Identity/CancelEmailChange', null);
  }

  // ---- two-step verification (D-U5) ----

  async setupTwoFactor(password: string): Promise<TwoFactorSetupDto> {
    return zTwoFactorSetupDto.parse(
      await this.post('Identity/TwoFactor/Setup', { password }),
    );
  }

  async enableTwoFactor(code: string): Promise<string[]> {
    return zRecoveryCodesDto.parse(
      await this.post('Identity/TwoFactor/Enable', { code }),
    ).recoveryCodes;
  }

  disableTwoFactor(password: string, code: string): Promise<void> {
    return this.send('Identity/TwoFactor/Disable', { password, code });
  }

  /** Needs the password and a code from the app or an old recovery code; an e-mail tells the user (KON-05). */
  async newRecoveryCodes(password: string, code: string): Promise<string[]> {
    return zRecoveryCodesDto.parse(
      await this.post('Identity/TwoFactor/RecoveryCodes', { password, code }),
    ).recoveryCodes;
  }

  // ---- delayed switch-off and trusted browsers (D1) ----

  /** The waiting request to switch two-step verification off, or null. Background request: the banner shows nothing on failure. */
  async twoFactorDisable(): Promise<TwoFactorDisablePendingDto | null> {
    return zTwoFactorDisableStatusDto.parse(
      await firstValueFrom(
        this.http.get<unknown>(this.url('Identity/TwoFactor/DisableRequest'), {
          context: errorToast('none'),
        }),
      ),
    ).pending;
  }

  /** Cancels the waiting request (204 also when nothing waits); two-step verification stays on. */
  async cancelTwoFactorDisable(): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(this.url('Identity/TwoFactor/DisableRequest'), {
        context: FORM_ERRORS,
      }),
    );
  }

  async trustedBrowsers(): Promise<TrustedBrowserDto[]> {
    return z
      .array(zTrustedBrowserDto)
      .parse(
        await firstValueFrom(
          this.http.get<unknown>(
            this.url('Identity/TwoFactor/TrustedBrowsers'),
          ),
        ),
      );
  }

  async removeTrustedBrowser(id: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(
        this.url(
          `Identity/TwoFactor/TrustedBrowsers/${encodeURIComponent(id)}`,
        ),
        { context: FORM_ERRORS },
      ),
    );
  }

  async removeAllTrustedBrowsers(): Promise<void> {
    await this.post('Identity/TwoFactor/TrustedBrowsers/RemoveAll', null);
  }

  // ---- Google (D-U6) ----

  /** Needs a current confirmation (`reauth*`). */
  unlinkGoogle(): Promise<void> {
    return this.send('Identity/Google/Unlink', null);
  }

  // ---- "Potwierdź, że to Ty" (re-authentication, docs/ARCHITECTURE.md § 3.2) ----

  async reauthStatus(): Promise<ReauthStatus> {
    return zReauthStatus.parse(
      await firstValueFrom(
        this.http.get<unknown>(this.url('Identity/Reauth'), {
          context: FORM_ERRORS,
        }),
      ),
    );
  }

  /** First way 1. 400 `INVALID_PASSWORD` (`attemptsLeft`), 429 with `Retry-After`. */
  async reauthPassword(password: string): Promise<ReauthResult> {
    return zReauthResult.parse(
      await this.post('Identity/Reauth/Password', { password }),
    );
  }

  /** First way 2, step 1: e-mails a code; the answer is the seconds until another may be asked for. */
  async requestReauthCode(): Promise<number> {
    return zReauthCodeSentDto.parse(
      await this.post('Identity/Reauth/EmailCode/Request', null),
    ).resendInSeconds;
  }

  /** First way 2, step 2. 400 `INVALID_SIGN_IN_CODE`. */
  async reauthEmailCode(code: string): Promise<ReauthResult> {
    return zReauthResult.parse(
      await this.post('Identity/Reauth/EmailCode', { code }),
    );
  }

  /** The second step: a code from the app or a recovery code. 400 `INVALID_TWO_FACTOR_CODE`. */
  async reauthTwoFactor(
    proof: { code: string } | { recoveryCode: string },
  ): Promise<ReauthResult> {
    return zReauthResult.parse(
      await this.post('Identity/Reauth/TwoFactor', proof),
    );
  }

  // ---- sessions (D-U7) ----

  async sessions(): Promise<SessionDto[]> {
    return z
      .array(zSessionDto)
      .parse(
        await firstValueFrom(
          this.http.get<unknown>(this.url('Identity/Sessions')),
        ),
      );
  }

  async revokeSession(id: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<unknown>(
        this.url(`Identity/Sessions/${encodeURIComponent(id)}`),
        { context: FORM_ERRORS },
      ),
    );
  }

  async revokeOtherSessions(): Promise<number> {
    return zRevokedSessionsDto.parse(
      await this.post('Identity/Sessions/RevokeOthers', null),
    ).revoked;
  }

  // ---- deactivation and deletion (D-U8) ----

  /** 204: done (signed out); 202: confirmation link e-mailed. */
  deactivateAccount(password: string | null): Promise<AccountActionOutcome> {
    return this.accountAction(
      'Identity/DeactivateAccount',
      { password },
      () => null,
    );
  }

  /** 200 `{ deletionAt }`: deleted in 30 days (signed out). Needs a current confirmation (`reauth*`). */
  deleteAccount(confirmation: string): Promise<AccountActionOutcome> {
    return this.accountAction(
      'Identity/DeleteAccount',
      { confirmation },
      (body) => zAccountActionDto.parse(body).deletionAt ?? null,
    );
  }

  private accountAction(
    path: string,
    body: unknown,
    deletionAt: (body: unknown) => string | null,
  ): Promise<AccountActionOutcome> {
    return firstValueFrom(
      this.http
        .post<unknown>(this.url(path), body, {
          context: FORM_ERRORS,
          observe: 'response',
        })
        .pipe(
          map((response): AccountActionOutcome =>
            response.status === 202
              ? { kind: 'emailed' }
              : { kind: 'done', deletionAt: deletionAt(response.body) },
          ),
        ),
    );
  }

  private post(path: string, body: unknown): Promise<unknown> {
    return firstValueFrom(
      this.http.post<unknown>(this.url(path), body, { context: FORM_ERRORS }),
    );
  }

  private async send(path: string, body: unknown): Promise<void> {
    await this.post(path, body);
  }

  private url(path: string): string {
    return apiUrl(this.baseUrl, path);
  }
}
