import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  model,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowLeft,
  lucideCheck,
  lucideCircleAlert,
  lucideClock,
  lucideMail,
  lucidePencil,
  lucideRotateCcw,
  lucideSend,
} from '@ng-icons/lucide';
import {
  type AccountBlock,
  AuthStore,
  isTermsChanged,
  toAuthError,
} from '@fr-tech/auth/data-access';
import type { SignInStepDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import { apiErrorCode, toApiError } from '@fr-tech/shared/util-config';
import { fieldErrorKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, TERMS_VERSION } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardCheckboxComponent } from '@zard/components/checkbox';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  CENTER_LINK_CLASS,
  ERROR_CLASS,
  FIELD_CLASS,
  HEADING_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { emailSchema } from '../form-schemas';
import { type Cooldown, createCooldown } from '../shared/cooldown';
import { TermsReload } from '../shared/terms-reload';

/** The code is 6 digits; pasted text may carry spaces or dashes ("123 456"). */
const CODE = /^\d{6}$/;
const digitsOnly = (value: string) => value.replace(/\D/g, '').slice(0, 6);

/**
 * Sign-in with a code from the e-mail (docs/ARCHITECTURE.md § 3.2 D-U11), in
 * two steps like design V3: the address, then the six digits. The answer to
 * "send the code" is the same for every address, so the screen only says
 * "if the account exists". A right code with 2FA or a deactivated account
 * hands over to the usual next step (`step`).
 *
 * Three limits are kept apart, because each blocks one action only: sending
 * from step 1 (`lockout`, also the attempt limit of the address), sending
 * again from step 2 (`resendLimit`: a code that already arrived can still be
 * entered) and the verification request itself (`verifyLimit`). The counters
 * are quiet (`role="timer"`); one polite live region says "limit reached" and
 * "you can try again" once each.
 */
@Component({
  selector: 'app-email-code-login',
  imports: [
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardCheckboxComponent,
    ZardInputComponent,
  ],
  viewProviders: [
    provideIcons({
      lucideArrowLeft,
      lucideCheck,
      lucideCircleAlert,
      lucideClock,
      lucideMail,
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
  private readonly transloco = inject(TranslocoService);

  /** E-mail typed on the other tab, if any. */
  readonly email = model('');
  /** "Zapamiętaj mnie", shared with the password tab: the code sign-in is as long as the password one. */
  readonly rememberMe = model(false);
  protected readonly rememberField = form(this.rememberMe);
  readonly signedIn = output<void>();
  /** A right code that still needs 2FA or a reactivation. */
  readonly step = output<SignInStepDto>();
  /** The account was blocked after the code went out: the password tab shows the details. */
  readonly blocked = output<AccountBlock>();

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
  /** Step 1: too many requests, or the address is locked after wrong codes. */
  protected readonly lockout = createCooldown();
  /** Step 2: the Gateway refused "send again"; the code on its way can still be entered. */
  protected readonly resendLimit = createCooldown();
  /** Step 2: the Gateway refused the verification request; only "Zaloguj się" waits. */
  protected readonly verifyLimit = createCooldown();
  /** Text of the polite live region: said once per event, never once per second. */
  protected readonly announcement = signal('');
  private announcements = 0;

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

  constructor() {
    this.announceReady(this.lockout, 'auth.login.code.announce.ready', false);
    this.announceReady(
      this.verifyLimit,
      'auth.login.code.announce.ready',
      true,
    );
    this.announceReady(
      this.resendLimit,
      'auth.login.code.announce.resendReady',
      true,
    );
    this.announceReady(
      this.resendWait,
      'auth.login.code.announce.resendReady',
      true,
    );
  }

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;
  protected readonly termsPath = APP_PATHS.terms;
  private readonly termsReload = inject(TermsReload);
  protected readonly headingClass = HEADING_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;
  protected readonly stepClass =
    'm-0 flex items-center gap-2.5 text-[0.8125rem] font-semibold text-brand';
  /** Two-part progress bar of the step line: half filled on step 1, full on step 2. */
  protected readonly stepBarClass =
    'h-[5px] w-12 rounded-[5px] bg-[linear-gradient(to_right,var(--brand)_47%,transparent_47%_53%,var(--border)_53%)]';
  protected readonly stepBarDoneClass =
    'h-[5px] w-12 rounded-[5px] bg-[linear-gradient(to_right,var(--brand)_47%,transparent_47%_53%,var(--brand)_53%)]';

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

  /** "Zmień adres" and "Wróć": back to step 1 (design V3), focus on the address. */
  protected changeAddress(): void {
    this.confirming.set(false);
    this.announcement.set('');
    this.resetCode();
    this.focusAddress();
  }

  protected resend(): Promise<void> {
    return this.sendCode(true);
  }

  private focusCode(): void {
    afterNextRender(() => this.codeInput()?.nativeElement.focus(), {
      injector: this.injector,
    });
  }

  private focusAddress(): void {
    afterNextRender(() => this.document.getElementById('code-email')?.focus(), {
      injector: this.injector,
    });
  }

  /** Says the text once; the invisible suffix makes the same text count as a change. */
  private say(key: AuthKey): void {
    this.announcements++;
    this.announcement.set(
      this.transloco.translate(key) + (this.announcements % 2 ? '\u200B' : ''),
    );
  }

  /**
   * "You can try again" when a countdown that was running reaches zero, but
   * only while the step the countdown belongs to is on screen (`onCodeStep`):
   * after "Zmień adres" a ready resend on the hidden step 2 stays unsaid.
   */
  private announceReady(
    cooldown: Cooldown,
    key: AuthKey,
    onCodeStep: boolean,
  ): void {
    let wasActive = false;
    effect(() => {
      const active = cooldown.active();
      if (wasActive && !active && this.confirming() === onCodeStep) {
        untracked(() => this.say(key));
      }
      wasActive = active;
    });
  }

  /** The address is locked (wrong codes): back to step 1 with the countdown; focus stays useful. */
  private lockToStepOne(seconds: number | undefined): void {
    this.confirming.set(false);
    this.resetCode();
    this.lockout.start(seconds);
    this.say('auth.login.code.announce.limit');
    // From step 2 the pressed button is gone, from step 1 it is now disabled: either way the focus would be lost.
    this.focusAddress();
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
      this.focusCode();
    } catch (error) {
      this.showRequestError(error, again);
    } finally {
      this.busy.set(false);
    }
  }

  /** Step 2: signs in with the six digits. */
  private async verify(): Promise<void> {
    this.serverError.set(null);
    if (this.busy() || this.verifyLimit.active()) return;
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
        rememberMe: this.rememberMe(),
        // The fixed sentence under the button is the acceptance (decision A of the plan).
        acceptTerms: true,
        termsVersion: TERMS_VERSION,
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

  private showRequestError(error: unknown, again: boolean): void {
    const { code, retryAfter } = toAuthError(error);
    if (code === 'tooManyAttempts') {
      this.lockToStepOne(retryAfter);
      return;
    }
    const api = toApiError(error);
    if (api.kind === 'tooManyRequests') {
      // On step 2 only "send again" is limited: the code that already went out still works.
      (again ? this.resendLimit : this.lockout).start(
        api.retryAfter ?? undefined,
      );
      this.say('auth.login.code.announce.limit');
      // The button that was pressed is replaced by the countdown: keep the focus in the form.
      if (again) this.focusCode();
      else this.focusAddress();
      return;
    }
    this.serverError.set('auth.errors.generic');
  }

  /**
   * 409 TERMS_CHANGED after a right code: the new text ships with a new app
   * version. Code and address are dropped (not carried over); the page reloads
   * to `/register?terms=changed` (the warning). No new version: back to step 1.
   */
  private async reloadForNewTerms(): Promise<void> {
    this.code.set('');
    if (await this.termsReload.prepare()) {
      this.termsReload.reload();
    } else {
      this.serverError.set('auth.errors.generic');
    }
  }

  private showVerifyError(error: unknown): void {
    const { code, retryAfter, block } = toAuthError(error);
    if (code === 'tooManyAttempts') {
      // Five wrong codes lock the address: back to step 1 with the countdown.
      this.lockToStepOne(retryAfter);
      return;
    }
    const api = toApiError(error);
    if (api.kind === 'tooManyRequests') {
      // The Gateway limit of this network: keep the digits, wait, try again.
      this.verifyLimit.start(api.retryAfter ?? undefined);
      this.say('auth.login.code.announce.limit');
      return;
    }
    if (isTermsChanged(error)) {
      void this.reloadForNewTerms();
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
