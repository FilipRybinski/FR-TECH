import { DatePipe } from '@angular/common';
import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
} from '@angular/core';
import { form, FormField, FormRoot, validate } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { apiErrorCode } from '@myapp/shared/util-config';
import { AuthStore, toAuthError } from '@myapp/auth/data-access';
import type { SignInStepDto } from '@myapp/shared/util-api-contracts/identity/types';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  ERROR_CLASS,
  FIELD_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { createCooldown } from '../shared/cooldown';
import { NoSecondStep } from './no-second-step';

/** 6 digits; spaces allowed ("123 456", as the apps show it). */
const APP_CODE = /^\d{6}$/;
/** `xxxx-xxxx`, letters and digits, any case, dash optional. */
const RECOVERY_CODE = /^[a-z0-9]{4}-?[a-z0-9]{4}$/i;

const compact = (value: string) => value.replace(/\s+/g, '');

/**
 * The step after a correct password (docs/ARCHITECTURE.md § 3.2 D-U5, D-U8):
 * the code of the authenticator app (or a recovery code), then, for a
 * deactivated or deleted account, "Aktywuj konto" / "Przywróć konto".
 */
@Component({
  selector: 'app-sign-in-step',
  imports: [
    DatePipe,
    FormField,
    FormRoot,
    NoSecondStep,
    TranslocoDirective,
    ZardButtonComponent,
    ZardInputComponent,
  ],
  templateUrl: './sign-in-step.html',
})
export class SignInStepPanel {
  private readonly store = inject(AuthStore);

  readonly step = input.required<SignInStepDto>();
  /** Back from Google (`?reactivate=`): deactivated or deleted is not known. */
  readonly inactive = input(false);
  /** The address typed on the sign-in form, offered to "Nie mam dostępu do drugiego kroku". */
  readonly email = input('');
  readonly signedIn = output<void>();
  readonly back = output<void>();

  /** The step shown now: the 2FA answer can be a reactivation step. */
  protected readonly current = linkedSignal(() => this.step());
  protected readonly recovery = signal(false);
  /** "Nie mam dostępu do drugiego kroku": the delayed switch-off screen replaces the code form. */
  protected readonly noAccess = signal(false);
  protected readonly serverError = signal<AuthKey | null>(null);
  protected readonly busy = signal(false);
  protected readonly lockout = createCooldown();

  private readonly model = signal({ code: '' });
  protected readonly form = form(
    this.model,
    (path) => {
      validate(path.code, ({ value }) => {
        const code = compact(value());
        if (!code)
          return { kind: 'required', message: 'auth.errors.codeRequired' };
        if (this.recovery()) {
          return RECOVERY_CODE.test(code)
            ? undefined
            : { kind: 'format', message: 'auth.errors.recoveryInvalid' };
        }
        return APP_CODE.test(code)
          ? undefined
          : { kind: 'format', message: 'auth.errors.codeInvalid' };
      });
    },
    {
      submission: {
        action: async () => {
          await this.verify();
          return undefined;
        },
      },
    },
  );

  protected readonly isTwoFactor = computed(
    () => this.current().code === 'TWO_FACTOR_REQUIRED',
  );

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;

  protected codeError(): AuthKey | null {
    return fieldErrorKey(this.form.code(), isAuthKey, 'auth.errors.generic');
  }

  protected toggleRecovery(): void {
    this.recovery.update((value) => !value);
    this.model.set({ code: '' });
    this.form().reset();
    this.serverError.set(null);
  }

  private async verify(): Promise<void> {
    const challenge = this.current().challenge;
    if (!challenge || this.lockout.active()) return;
    this.serverError.set(null);
    const code = compact(this.model().code);
    try {
      const result = await this.store.completeTwoFactor(
        this.recovery()
          ? { challenge, recoveryCode: code }
          : { challenge, code },
      );
      if (result.kind === 'signedIn') {
        this.signedIn.emit();
      } else {
        this.current.set(result.step);
      }
    } catch (error) {
      this.showError(error);
    }
  }

  /** "Aktywuj konto" / "Przywróć konto". */
  protected async reactivate(): Promise<void> {
    const ticket = this.current().reactivation;
    if (!ticket || this.busy()) return;
    this.busy.set(true);
    this.serverError.set(null);
    try {
      await this.store.reactivate(ticket);
      this.signedIn.emit();
    } catch (error) {
      this.showError(error);
    } finally {
      this.busy.set(false);
    }
  }

  private showError(error: unknown): void {
    const { code, retryAfter } = toAuthError(error);
    if (code === 'tooManyAttempts') {
      this.lockout.start(retryAfter);
      return;
    }
    if (code === 'unexpected') return;
    switch (apiErrorCode(error)) {
      case 'INVALID_TWO_FACTOR_CODE':
        this.serverError.set('auth.errors.wrongCode');
        break;
      case 'TWO_FACTOR_CHALLENGE_EXPIRED':
        this.serverError.set('auth.errors.challengeExpired');
        break;
      case 'REACTIVATION_EXPIRED':
        this.serverError.set('auth.errors.reactivationExpired');
        break;
      default:
        this.serverError.set('auth.errors.generic');
    }
  }
}
