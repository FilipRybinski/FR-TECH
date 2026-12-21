import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormField, FormRoot, form, validate } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  ACCOUNT_RULES,
  compactCode,
  isAppCode,
  isDeleteConfirmation,
  isRecoveryCode,
} from '@fr-tech/account/data-access';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardDialogImports } from '@zard/components/dialog';
import { ZardSkeletonComponent } from '@zard/components/skeleton';
import { ZardInputComponent } from '@zard/components/input';
import QRCode from 'qrcode';

import { SettingsActions } from './settings-actions';

const initial = {
  password: '',
  newPassword: '',
  repeat: '',
  email: '',
  code: '',
  confirmation: '',
};

@Component({
  selector: 'app-settings-dialog',
  imports: [
    FormField,
    FormRoot,
    TranslocoDirective,
    ZardButtonComponent,
    ZardDialogImports,
    ZardInputComponent,
    ZardSkeletonComponent,
  ],
  templateUrl: './settings-dialog.html',
})
export class SettingsDialog {
  protected readonly actions = inject(SettingsActions);
  protected readonly step = signal(1);
  protected readonly secret = signal('');
  protected readonly qr = signal('');
  protected readonly codes = signal<string[]>([]);
  protected readonly copied = signal(false);
  protected readonly fields = signal(initial);
  protected readonly needsPassword = computed(() => {
    const action = this.actions.action();
    if (action === 'setup') return this.step() === 1;
    if (action === 'deactivate') return this.actions.hasPassword;
    return (
      action !== null &&
      action !== 'revoke' &&
      action !== 'revokeOthers' &&
      action !== 'email' &&
      action !== 'unlink' &&
      action !== 'delete'
    );
  });

  protected readonly form = form(
    this.fields,
    (path) => {
      validate(path.password, ({ value }) =>
        this.needsPassword() &&
        (!value() || value().length > ACCOUNT_RULES.currentPasswordMax)
          ? { kind: 'password' }
          : undefined,
      );
      validate(path.newPassword, ({ value, valueOf }) =>
        this.actions.action() === 'password' &&
        (value().length < ACCOUNT_RULES.passwordMin ||
          value().length > ACCOUNT_RULES.passwordMax ||
          !/[0-9]/.test(value()) ||
          value() === valueOf(path.password))
          ? { kind: 'newPassword' }
          : undefined,
      );
      validate(path.repeat, ({ value, valueOf }) =>
        this.actions.action() === 'password' &&
        (!value() || value() !== valueOf(path.newPassword))
          ? { kind: 'repeat' }
          : undefined,
      );
      validate(path.email, ({ value }) =>
        this.actions.action() === 'email' &&
        (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value().trim()) ||
          value().trim().length > ACCOUNT_RULES.emailMax ||
          value().trim().toLowerCase() ===
            this.actions.currentEmail.toLowerCase())
          ? { kind: 'email' }
          : undefined,
      );
      validate(path.code, ({ value }) =>
        (this.asksForAnyCode() ||
          (this.actions.action() === 'setup' && this.step() === 3)) &&
        !isAppCode(value()) &&
        !(this.asksForAnyCode() && isRecoveryCode(value()))
          ? { kind: 'code' }
          : undefined,
      );
      validate(path.confirmation, ({ value }) =>
        this.actions.action() === 'delete' && !isDeleteConfirmation(value())
          ? { kind: 'confirmation' }
          : undefined,
      );
    },
    { submission: { action: () => this.submit() } },
  );

  constructor() {
    effect(() => {
      if (this.actions.action() === null) {
        this.form().reset(initial);
        this.step.set(1);
        this.secret.set('');
        this.qr.set('');
        this.codes.set([]);
        this.copied.set(false);
      }
    });
  }

  /** Switching off 2FA and creating new recovery codes take a code from the app or a recovery code (KON-05). */
  protected asksForAnyCode(): boolean {
    const action = this.actions.action();
    return action === 'disable' || action === 'codes';
  }

  protected visibility(visible: boolean): void {
    if (!visible) this.close();
  }

  protected close(): void {
    this.actions.action.set(null);
    this.actions.error.set(null);
  }

  protected async copy(): Promise<void> {
    const result = await this.actions.run(() =>
      navigator.clipboard.writeText(this.codes().join('\n')),
    );
    this.copied.set(result !== null);
  }

  protected download(): void {
    const url = URL.createObjectURL(
      new Blob([this.codes().join('\n') + '\n'], { type: 'text/plain' }),
    );
    const link = document.createElement('a');
    link.href = url;
    link.download = 'recovery-codes.txt';
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  private async submit(): Promise<void> {
    const action = this.actions.action();
    const { password, newPassword, email, code, confirmation } = this.fields();
    const { api } = this.actions;
    if (action === 'setup') {
      if (this.step() === 1) {
        const result = await this.actions.run(() =>
          api.setupTwoFactor(password),
        );
        if (result) {
          this.secret.set(result.value.secret);
          try {
            this.qr.set(
              await QRCode.toDataURL(result.value.otpauthUri, { width: 220 }),
            );
          } catch {
            // The manual key remains available.
          }
          this.step.set(2);
        }
      } else if (this.step() === 3) {
        const result = await this.actions.run(() =>
          api.enableTwoFactor(compactCode(code)),
        );
        if (result) {
          this.codes.set(result.value);
          this.step.set(4);
          this.secret.set('');
          this.qr.set('');
          this.actions.updated(true);
        } else if (
          this.actions.error() === 'settings.apiErrors.TWO_FACTOR_SETUP_EXPIRED'
        ) {
          this.form().reset(initial);
          this.step.set(1);
        }
      }
      return;
    }

    if (action === 'codes') {
      const result = await this.actions.run(() =>
        api.newRecoveryCodes(password, compactCode(code)),
      );
      if (result) {
        this.codes.set(result.value);
        this.actions.updated();
      }
      return;
    }

    if (action === 'deactivate' || action === 'delete') {
      const credential = this.actions.hasPassword ? password : null;
      const result =
        action === 'delete'
          ? await this.actions.run(
              () => api.deleteAccount(confirmation.trim()),
              'del',
            )
          : await this.actions.run(() => api.deactivateAccount(credential));
      if (result) {
        this.close();
        await this.actions.signedOut();
      }
      return;
    }

    if (action === null) return;
    const result = await this.actions.run(
      async () => {
        switch (action) {
          case 'password':
            return api.changePassword({
              currentPassword: password,
              newPassword,
            });
          case 'email':
            return api.requestEmailChange(email.trim());
          case 'disable':
            return api.disableTwoFactor(password, compactCode(code));
          case 'unlink':
            return api.unlinkGoogle();
          case 'revoke':
            return api.revokeSession(this.actions.sessionId);
          case 'revokeOthers':
            return api.revokeOtherSessions();
        }
      },
      action === 'email' ? 'email' : action === 'unlink' ? 'dis' : undefined,
    );
    if (result) {
      this.actions.updated(
        action === 'password' || action === 'disable' || action === 'unlink',
      );
      this.actions.notify(
        action === 'email' ? 'settings.linkSent' : 'settings.updated',
      );
      this.close();
    }
  }
}
