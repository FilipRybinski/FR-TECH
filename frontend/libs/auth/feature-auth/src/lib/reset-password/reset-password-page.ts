import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validate,
  validateStandardSchema,
  type ValidationError,
} from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideCircle,
  lucideCircleAlert,
  lucideEye,
  lucideEyeOff,
  lucideInfo,
  lucideLoaderCircle,
  lucideLock,
  lucideMail,
  lucideShieldCheck,
} from '@ng-icons/lucide';
import {
  AuthStore,
  isInvalidAccountLink,
  isTwoFactorRequired,
  toAuthError,
} from '@fr-tech/auth/data-access';
import { apiAttemptsLeft, apiErrorCode } from '@fr-tech/shared/util-config';
import { fieldErrorKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  CENTER_LINK_CLASS,
  ERROR_CLASS,
  FIELD_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import {
  PASSWORD_RULES,
  resetPasswordSchema,
  type ResetPasswordModel,
} from '../form-schemas';
import { NoSecondStep } from '../login-form/no-second-step';
import { AuthAlert } from '../shared/auth-alert';
import { AuthSteps } from '../shared/auth-steps';
import { createCooldown } from '../shared/cooldown';
import { takeTokenFromHash } from '../shared/fragment-token';
import { LinkExpired } from '../link-expired/link-expired';
import { AuthLayout } from '../shared/auth-layout';
import { ScreenHeading } from '../shared/screen-heading';

type ResetState = 'checking' | 'form' | 'done' | 'expired';
/** Step 1 is the new password, step 2 the code (only for an account with two-step verification); `noCodes` is "Nie masz telefonu ani kodów?". */
type ResetStep = 'password' | 'code' | 'noCodes';
/** Why the last try of the code failed: wrong app code (a4), unknown recovery code (a6), bad format (a6f), no connection (a2n). */
type CodeFailure = 'wrong' | 'unknown' | 'format' | 'network';

const APP_CODE = /^\d{6}$/;
const RECOVERY_CODE = /^[0-9a-z]{4}-[0-9a-z]{4}$/i;
type ResetField = keyof ResetPasswordModel;

/**
 * /reset-password#token=…: the new password form (the older ?token=… link works too). The token
 * leaves the address bar at once and stays in this tab's memory only. A read-only check
 * (`ResetPassword/Check`, the link is not used) runs first, so a used or expired link shows
 * "Link wygasł" before the user types a password. When the check itself fails (network, 5xx)
 * the form shows anyway and the save decides (400 InvalidAccountLink → "Link wygasł"). SPEC § 4.7.
 */
@Component({
  selector: 'app-reset-password-page',
  imports: [
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
    AuthLayout,
    LinkExpired,
    ScreenHeading,
    AuthAlert,
    AuthSteps,
    NoSecondStep,
  ],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideCircle,
      lucideCircleAlert,
      lucideEye,
      lucideEyeOff,
      lucideInfo,
      lucideLoaderCircle,
      lucideLock,
      lucideMail,
      lucideShieldCheck,
    }),
  ],
  templateUrl: './reset-password-page.html',
  host: { class: 'contents' },
})
export class ResetPasswordPage {
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly fromHash = signal<string | null>(
    takeTokenFromHash(inject(DOCUMENT)),
  );

  /** Query parameter of an older e-mail link (never shown or logged); removed from the address. */
  readonly token = input<string | undefined>(undefined);
  private readonly linkToken = computed<string | null>(
    () => this.fromHash() ?? this.token() ?? null,
  );

  /** The link check: pending until the answer; a failed check lets the form show (the save decides). */
  private readonly verdict = signal<'checking' | 'usable' | 'dead'>('checking');
  private readonly saved = signal<'done' | 'expired' | null>(null);
  /** Without a token in the link there is nothing to save: "Link wygasł" at once. */
  protected readonly state = computed<ResetState>(() => {
    const saved = this.saved();
    if (saved) return saved;
    if (!this.linkToken()) return 'expired';
    const verdict = this.verdict();
    return verdict === 'dead'
      ? 'expired'
      : verdict === 'usable'
        ? 'form'
        : 'checking';
  });

  private readonly model = signal<ResetPasswordModel>({
    password: '',
    confirmPassword: '',
  });
  protected readonly form = form(
    this.model,
    (path) => {
      validateStandardSchema(path, resetPasswordSchema);
      validate(path.confirmPassword, ({ value, valueOf }) =>
        value() && value() !== valueOf(path.password)
          ? { kind: 'mismatch', message: 'auth.errors.mismatch' }
          : undefined,
      );
    },
    { submission: { action: () => this.submit() } },
  );

  constructor() {
    // A new step starts at its field: the keyboard and screen reader user lands on the code input.
    effect(() => {
      const input = this.codeInput();
      if (input && !this.lockedOut())
        untracked(() => input.nativeElement.focus());
    });
    effect(() => {
      const token = this.linkToken();
      if (token) untracked(() => void this.check(token));
    });
    effect(() => {
      const legacy = this.token();
      if (!legacy) return;
      this.fromHash.set(legacy);
      void this.router.navigate([], {
        queryParams: { token: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    });
  }

  private async check(token: string): Promise<void> {
    this.verdict.set('checking');
    try {
      const result = await this.store.checkResetPassword(token);
      // The answer says upfront whether a code will be asked for, so the page shows "Krok 1 z 2" from the start.
      if (result?.twoFactorRequired) this.needsCode.set(true);
      this.verdict.set('usable');
    } catch (error) {
      this.verdict.set(isInvalidAccountLink(error) ? 'dead' : 'usable');
    }
  }

  protected readonly showPassword = signal<boolean>(false);
  protected readonly rules = computed(() =>
    PASSWORD_RULES.map((rule) => ({
      label: rule.label,
      met: rule.test(this.model().password),
    })),
  );
  /** The live mismatch message shows as soon as the second field is typed. */
  protected readonly mismatch = computed(() => {
    const { password, confirmPassword } = this.model();
    return confirmPassword !== '' && confirmPassword !== password;
  });

  /**
   * An account with two-step verification: the backend answers TWO_FACTOR_REQUIRED to a good link without a code and
   * changes nothing (KON-R02); the form then asks for a code from the app or a recovery code.
   */
  protected readonly needsCode = signal<boolean>(false);
  protected readonly step = signal<ResetStep>('password');
  /** Panel of the mockup: a1/a10 the new password, a2-a7 the second step, a9 done. */
  protected readonly intro = computed<'reset' | 'secondStep' | 'done'>(() =>
    this.state() === 'done'
      ? 'done'
      : this.step() === 'password'
        ? 'reset'
        : 'secondStep',
  );
  protected readonly recovery = signal<boolean>(false);
  protected readonly code = signal<string>('');
  protected readonly failure = signal<CodeFailure | null>(null);
  /** Tries left before the pause (a4: "Zostały 3 próby"), from the same counter as the sign-in; null = not told. */
  protected readonly attemptsLeft = signal<number | null>(null);
  protected readonly attemptsKey = computed<AuthKey>(() =>
    this.attemptsLeft() === 1
      ? 'auth.reset.attemptsOne'
      : this.attemptsLeft() === 0
        ? 'auth.reset.attemptsNone'
        : 'auth.reset.attemptsMany',
  );
  /** 429 TOO_MANY_ATTEMPTS: the code cannot be tried until the countdown ends (a7). */
  protected readonly lockout = createCooldown();
  protected readonly lockedOut = signal<boolean>(false);
  private readonly codeInput = viewChild('codeInput', { read: ElementRef });
  /** The text under the code field for the last failure (a4, a6, a6f). */
  protected readonly codeError = computed<AuthKey | null>(() => {
    switch (this.failure()) {
      case 'wrong':
        return 'auth.reset.wrongField';
      case 'unknown':
        return 'auth.reset.unknownField';
      case 'format':
        return this.recovery()
          ? 'auth.reset.formatField'
          : 'auth.reset.codeFormat';
      default:
        return null;
    }
  });

  protected readonly canSubmit = computed(() =>
    this.step() === 'code'
      ? this.code().trim() !== '' && !this.lockout.active()
      : this.rules().every((rule) => rule.met) &&
        !this.mismatch() &&
        this.model().confirmPassword !== '',
  );

  protected readonly loginPath = APP_PATHS.login;
  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  /** Mockup a1e: 48 px field, 12 px radius, 2 px solid error border without a ring. */
  protected readonly passwordFieldClass =
    'h-12 rounded-[12px] border-border bg-card px-3 text-[0.9375rem] md:text-[0.9375rem] dark:bg-card shadow-[0_2px_4px_color-mix(in_srgb,var(--brand)_4%,transparent)] aria-invalid:border-2 aria-invalid:border-destructive aria-invalid:ring-0 dark:aria-invalid:border-destructive dark:aria-invalid:ring-0';
  protected readonly resetSubmitClass = `${SUBMIT_CLASS} rounded-[12px] font-bold`;
  protected readonly linkClass = LINK_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;

  protected error(name: ResetField): AuthKey | null {
    if (name === 'confirmPassword' && this.mismatch()) {
      return 'auth.errors.mismatch';
    }
    return fieldErrorKey(this.form[name](), isAuthKey, 'auth.errors.generic');
  }

  protected setCode(value: string): void {
    this.code.set(value);
    this.failure.set(null);
    this.attemptsLeft.set(null);
  }

  protected toggleRecovery(): void {
    this.recovery.update((on) => !on);
    this.code.set('');
    this.failure.set(null);
    this.attemptsLeft.set(null);
  }

  /** "Nie mam też kodów zapasowych": the way through the mailbox (delayed switch-off), and back. */
  protected showNoCodes(): void {
    this.step.set('noCodes');
  }

  protected backToCode(): void {
    this.step.set('code');
  }

  /** After the pause (a7) the same link works again: back to the code step. */
  protected retryAfterLock(): void {
    if (this.lockout.active()) return;
    this.lockedOut.set(false);
    this.failure.set(null);
  }

  /** Step 1 only moves on when the account has a second step (nothing is sent yet); otherwise it saves. */
  private async submit(): Promise<ValidationError.WithOptionalFieldTree[]> {
    if (this.step() === 'password' && this.needsCode()) {
      this.step.set('code');
      return [];
    }
    return this.save();
  }

  private async save(): Promise<ValidationError.WithOptionalFieldTree[]> {
    const token = this.linkToken();
    if (!token) {
      this.saved.set('expired');
      return [];
    }
    if (this.lockout.active()) return [];
    this.failure.set(null);
    const code = this.code().trim();
    if (this.step() === 'code') {
      // The format is checked here: a typo costs no attempt (a6f).
      const valid = this.recovery()
        ? RECOVERY_CODE.test(code)
        : APP_CODE.test(code);
      if (!valid) {
        this.failure.set('format');
        return [];
      }
    }
    try {
      await this.store.resetPassword({
        token,
        password: this.model().password,
        ...(this.needsCode() && this.step() === 'code' ? { code } : {}),
      });
      this.saved.set('done');
      return [];
    } catch (error) {
      if (isInvalidAccountLink(error)) {
        this.saved.set('expired');
        return [];
      }
      if (isTwoFactorRequired(error)) {
        this.needsCode.set(true);
        this.step.set('code');
        return [];
      }
      const failure = toAuthError(error);
      if (failure.code === 'tooManyAttempts') {
        this.lockout.start(failure.retryAfter);
        this.lockedOut.set(true);
        return [];
      }
      if (apiErrorCode(error) === 'INVALID_TWO_FACTOR_CODE') {
        this.attemptsLeft.set(apiAttemptsLeft(error));
        this.failure.set(this.recovery() ? 'unknown' : 'wrong');
        return [];
      }
      if (failure.code === 'unexpected') {
        this.failure.set('network');
        return [];
      }
      const { fields } = failure;
      if (fields.password) this.step.set('password');
      return fields.password
        ? [
            {
              kind: 'server',
              fieldTree: this.form.password,
              message: 'auth.errors.server.password',
            },
          ]
        : [];
    }
  }
}
