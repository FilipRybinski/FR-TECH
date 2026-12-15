import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowLeft,
  lucideCheck,
  lucideCircleAlert,
  lucideClock,
  lucidePencil,
  lucideRotateCcw,
  lucideSend,
} from '@ng-icons/lucide';
import {
  type AccountBlock,
  AuthStore,
  toAuthError,
} from '@myapp/auth/data-access';
import type { SignInStepDto } from '@myapp/shared/util-api-contracts/identity/types';
import { apiErrorCode, toApiError } from '@myapp/shared/util-config';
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
import { emailSchema } from '../form-schemas';
import { createCooldown } from '../shared/cooldown';

/** The code is 6 digits; pasted text may carry spaces or dashes ("123 456"). */
const CODE = /^\d{6}$/;
const digitsOnly = (value: string) => value.replace(/\D/g, '').slice(0, 6);

/**
 * Sign-in with a code from the e-mail (docs/ARCHITECTURE.md § 3.2 D-U11), in
 * two steps like design V3: the address, then the six digits. The answer to
 * "send the code" is the same for every address, so the screen only says
 * "if the account exists". A right code with 2FA or a deactivated account
 * hands over to the usual next step (`step`).
 */
@Component({
  selector: 'app-email-code-login',
  imports: [
    FormField,
    FormRoot,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
  ],
  viewProviders: [
    provideIcons({
      lucideArrowLeft,
      lucideCheck,
      lucideCircleAlert,
      lucideClock,
      lucidePencil,
      lucideRotateCcw,
      lucideSend,
    }),
  ],
  templateUrl: './email-code-login.html',
})
export class EmailCodeLogin {
  private readonly store = inject(AuthStore);
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);

  /** E-mail typed on the other tab, if any. */
  readonly email = model('');
  readonly signedIn = output<void>();
  /** A right code that still needs 2FA or a reactivation. */
  readonly step = output<SignInStepDto>();
  /** The account was blocked after the code went out: the password tab shows the details. */
  readonly blocked = output<AccountBlock>();
  /** "Wróć do logowania": back to the password tab. */
  readonly back = output<void>();

  /** Step 2 (the six digits) is on screen; the host hides its own heading and switch then. */
  readonly confirming = model(false);
  /** The address the code went to (trimmed). */
  protected readonly sentTo = signal('');
  protected readonly busy = signal(false);
  protected readonly serverError = signal<AuthKey | null>(null);
  /** The code was refused: red field, message, hint to ask for a new one. */
  protected readonly invalidCode = signal(false);
  /** "Ponowna wysyłka za 00:28". */
  protected readonly resendWait = createCooldown();
  /** Too many requests or attempts: sending is blocked until it ends. */
  protected readonly lockout = createCooldown();

  private readonly codeInput = viewChild('codeInput', {
    read: ElementRef<HTMLInputElement>,
  });

  /** Starts from the address of the other tab; typing here goes on from there. */
  private readonly emailModel = linkedSignal(() => ({ email: this.email() }));
  protected readonly emailForm = form(
    this.emailModel,
    (path) => validateStandardSchema(path, emailSchema),
    {
      submission: {
        action: async () => {
          await this.sendCode();
          return undefined;
        },
      },
    },
  );

  protected readonly code = signal('');

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;

  /** The input needs more than the shown digits: no half-finished submit. */
  protected readonly codeComplete = computed(() => CODE.test(this.code()));

  protected emailError(): AuthKey | null {
    return fieldErrorKey(
      this.emailForm.email(),
      isAuthKey,
      'auth.errors.generic',
    );
  }

  /** Keeps digits only, so pasted "123 456" works; no `maxlength`, it would cut that paste. */
  protected onCodeInput(event: Event): void {
    const input = event.target;
    if (!(input instanceof HTMLInputElement)) return;
    const digits = digitsOnly(input.value);
    if (input.value !== digits) input.value = digits;
    this.code.set(digits);
    this.serverError.set(null);
    this.invalidCode.set(false);
  }

  /** Submit of step 2. */
  protected submitCode(event: Event): void {
    event.preventDefault();
    void this.verify();
  }

  protected changeAddress(): void {
    this.confirming.set(false);
    this.resetCode();
    afterNextRender(() => this.document.getElementById('code-email')?.focus(), {
      injector: this.injector,
    });
  }

  protected resend(): Promise<void> {
    return this.sendCode(true);
  }

  private resetCode(): void {
    this.code.set('');
    this.serverError.set(null);
    this.invalidCode.set(false);
  }

  /** Step 1 (and "Wyślij kod ponownie"): asks for the code. */
  private async sendCode(again = false): Promise<void> {
    if (this.lockout.active() || (again && this.resendWait.active())) return;
    const email = (again ? this.sentTo() : this.emailModel().email).trim();
    this.serverError.set(null);
    this.busy.set(true);
    try {
      await this.store.requestSignInCode(email);
      this.sentTo.set(email);
      this.email.set(email);
      this.resetCode();
      this.resendWait.start();
      this.confirming.set(true);
      afterNextRender(() => this.codeInput()?.nativeElement.focus(), {
        injector: this.injector,
      });
    } catch (error) {
      this.showRequestError(error);
    } finally {
      this.busy.set(false);
    }
  }

  /** Step 2: signs in with the six digits. */
  private async verify(): Promise<void> {
    this.serverError.set(null);
    if (this.busy() || this.lockout.active()) return;
    if (!this.codeComplete()) {
      this.invalidCode.set(false);
      this.serverError.set(
        this.code() ? 'auth.login.code.incomplete' : 'auth.login.code.required',
      );
      return;
    }
    this.busy.set(true);
    try {
      const result = await this.store.loginWithCode({
        email: this.sentTo(),
        code: this.code(),
        rememberMe: false,
      });
      if (result.kind === 'signedIn') {
        this.signedIn.emit();
      } else {
        this.step.emit(result.step);
      }
    } catch (error) {
      this.showVerifyError(error);
    } finally {
      this.busy.set(false);
    }
  }

  private showRequestError(error: unknown): void {
    const { code, retryAfter } = toAuthError(error);
    if (code === 'tooManyAttempts') {
      this.lockout.start(retryAfter);
      return;
    }
    if (toApiError(error).kind === 'tooManyRequests') {
      this.lockout.start(toApiError(error).retryAfter ?? undefined);
      return;
    }
    this.serverError.set('auth.errors.generic');
  }

  private showVerifyError(error: unknown): void {
    const { code, retryAfter, block } = toAuthError(error);
    if (code === 'tooManyAttempts') {
      // Five wrong codes lock the address: back to step 1 with the countdown.
      this.confirming.set(false);
      this.resetCode();
      this.lockout.start(retryAfter);
      return;
    }
    if (code === 'unexpected') return;
    if (apiErrorCode(error) === 'INVALID_SIGN_IN_CODE') {
      this.invalidCode.set(true);
      this.serverError.set('auth.login.code.invalid');
      return;
    }
    if (code === 'accountBlocked') {
      this.blocked.emit(block ?? { until: null, reason: null });
      return;
    }
    this.serverError.set('auth.errors.generic');
  }
}
