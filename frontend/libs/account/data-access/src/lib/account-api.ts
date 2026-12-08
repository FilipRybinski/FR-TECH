import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import type {
  AccountDto,
  IdentityDto,
  ChangePasswordRequest,
  SessionDto,
  TwoFactorSetupDto,
  UpdateProfileRequest,
} from '@myapp/shared/util-api-contracts/identity/types';
import {
  zAccountActionDto,
  zAccountDto,
  zIdentityDto,
  zRecoveryCodesDto,
  zRevokedSessionsDto,
  zSessionDto,
  zTwoFactorSetupDto,
} from '@myapp/shared/util-api-contracts/identity/zod';
import { API_BASE_URL, apiUrl, errorToast } from '@myapp/shared/util-config';
import { firstValueFrom, map } from 'rxjs';
import * as z from 'zod/mini';

import type { AccountActionOutcome } from './models';

/** A form shows its own 4xx errors under the fields; the snackbar the rest. */
const FORM_ERRORS = errorToast('unexpected');

/**
 * HTTP client of the account settings (`/app/settings`,
 * docs/archive/ACCOUNT-SETTINGS.md § 3). Responses are parsed with Zod.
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

  /** Changes the name; returns the user as after sign-in (D-U2). */
  async updateProfile(request: UpdateProfileRequest): Promise<IdentityDto> {
    const body = await firstValueFrom(
      this.http.post<unknown>(this.url('Identity/UpdateProfile'), request, {
        context: FORM_ERRORS,
      }),
    );
    return zIdentityDto.parse(body);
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

  requestEmailChange(newEmail: string, password: string): Promise<void> {
    return this.send('Identity/RequestEmailChange', { newEmail, password });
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

  async newRecoveryCodes(password: string): Promise<string[]> {
    return zRecoveryCodesDto.parse(
      await this.post('Identity/TwoFactor/RecoveryCodes', { password }),
    ).recoveryCodes;
  }

  // ---- Google (D-U6) ----

  unlinkGoogle(password: string): Promise<void> {
    return this.send('Identity/Google/Unlink', { password });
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

  /** 200 `{ deletionAt }`: deleted in 30 days (signed out); 202: link e-mailed. */
  deleteAccount(
    password: string | null,
    confirmation: string,
  ): Promise<AccountActionOutcome> {
    return this.accountAction(
      'Identity/DeleteAccount',
      { password, confirmation },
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
