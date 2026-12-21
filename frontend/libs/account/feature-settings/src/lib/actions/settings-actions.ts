import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import {
  AccountApi,
  accountQueryKeys,
  fieldErrorCodes,
} from '@fr-tech/account/data-access';
import { AuthApi, AuthStore, authQueryKeys } from '@fr-tech/auth/data-access';
import { SnackbarStore } from '@fr-tech/shared/state';
import { toApiError } from '@fr-tech/shared/util-config';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { QueryClient } from '@tanstack/angular-query';

import { ReauthFlow, type ReauthContext } from '../reauth/reauth-flow';
import { isSettingsKey, type SettingsKey } from '../settings-keys';

type Action =
  | 'password'
  | 'email'
  | 'setup'
  | 'disable'
  | 'codes'
  | 'unlink'
  | 'revoke'
  | 'revokeOthers'
  | 'deactivate'
  | 'delete';

/** Actions that start with "Potwierdź, że to Ty" (a confirmation from the last 10 minutes passes at once). */
const REAUTH_OF: Partial<Record<Action, ReauthContext>> = {
  email: 'email',
  delete: 'del',
  unlink: 'dis',
};

@Injectable()
export class SettingsActions {
  readonly api = inject(AccountApi);
  private readonly cache = inject(QueryClient);
  private readonly auth = inject(AuthStore);
  private readonly authApi = inject(AuthApi);
  private readonly router = inject(Router);
  private readonly snackbar = inject(SnackbarStore);
  private readonly i18n = inject(TranslocoService);
  readonly reauth = inject(ReauthFlow);

  readonly action = signal<Action | null>(null);
  readonly busy = signal(false);
  readonly error = signal<SettingsKey | null>(null);
  readonly retryIn = signal(0);
  sessionId = '';
  hasPassword = true;
  currentEmail = '';

  private retryUntil = 0;

  constructor() {
    const timer = setInterval(() => {
      this.retryIn.set(
        Math.max(0, Math.ceil((this.retryUntil - Date.now()) / 1000)),
      );
    }, 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  open(
    action: Action,
    options?: {
      sessionId?: string;
      hasPassword?: boolean;
      currentEmail?: string;
    },
  ): void {
    if (this.busy() || this.reauth.context()) return;
    const context = REAUTH_OF[action];
    if (context) {
      void this.reauth.require(context).then((confirmed) => {
        if (confirmed) this.show(action, options);
      });
      return;
    }
    this.show(action, options);
  }

  private show(
    action: Action,
    options?: {
      sessionId?: string;
      hasPassword?: boolean;
      currentEmail?: string;
    },
  ): void {
    this.sessionId = options?.sessionId ?? '';
    this.hasPassword = options?.hasPassword ?? true;
    this.currentEmail = options?.currentEmail ?? '';
    this.error.set(null);
    this.action.set(action);
  }

  /** `context` marks a call that needs a confirmation: on REAUTH_* the window opens and the call is repeated once. */
  async run<T>(
    operation: () => Promise<T>,
    context?: ReauthContext,
  ): Promise<{ value: T } | null> {
    if (this.busy() || this.retryIn()) return null;
    this.busy.set(true);
    this.error.set(null);
    try {
      return {
        value: context
          ? await this.reauth.withConfirmation(context, operation)
          : await operation(),
      };
    } catch (error) {
      const problem = toApiError(error);
      if (problem.retryAfter) {
        this.retryUntil = Date.now() + problem.retryAfter * 1000;
        this.retryIn.set(problem.retryAfter);
      }
      const code = Object.values(fieldErrorCodes(error))[0] ?? problem.code;
      const key = 'settings.apiErrors.' + code;
      this.error.set(isSettingsKey(key) ? key : 'settings.operationFailed');
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  async immediate(
    action: 'sendPassword' | 'resendEmail' | 'cancelEmail' | 'cancelDisable',
  ): Promise<void> {
    const result = await this.run(() => {
      switch (action) {
        case 'sendPassword':
          return this.api.sendSetPasswordLink();
        case 'resendEmail':
          return this.api.resendEmailChange();
        case 'cancelEmail':
          return this.api.cancelEmailChange();
        case 'cancelDisable':
          return this.api.cancelTwoFactorDisable();
      }
    });
    if (result) {
      this.updated();
      this.notify(
        action === 'cancelEmail' || action === 'cancelDisable'
          ? 'settings.updated'
          : 'settings.linkSent',
      );
    }
  }

  /** "I can't use the second step": e-mails the link that starts the delayed turning off. */
  async sendDisableLink(email: string): Promise<void> {
    const result = await this.run(() =>
      this.authApi.requestTwoFactorDisableLink(email),
    );
    if (result) this.notify('settings.linkSent');
  }

  updated(session = false): void {
    void this.cache.invalidateQueries({ queryKey: accountQueryKeys.account() });
    void this.cache.invalidateQueries({
      queryKey: accountQueryKeys.twoFactorDisable(),
    });
    if (session)
      void this.cache.invalidateQueries({ queryKey: authQueryKeys.session() });
  }

  notify(key: SettingsKey): void {
    this.snackbar.success(this.i18n.translate(key));
  }

  async signedOut(): Promise<void> {
    await this.auth.refreshSession();
    try {
      await this.router.navigateByUrl(APP_PATHS.login);
    } finally {
      this.cache.removeQueries({ queryKey: accountQueryKeys.account() });
    }
  }
}
