import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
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
  lucideEye,
  lucideEyeOff,
  lucideLoaderCircle,
  lucideLock,
} from '@ng-icons/lucide';
import {
  AuthStore,
  isInvalidAccountLink,
  isTwoFactorRequired,
  toAuthError,
} from '@myapp/auth/data-access';
import { apiErrorCode } from '@myapp/shared/util-config';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { APP_PATHS } from '@myapp/shared/util-models';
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
import {
  PASSWORD_RULES,
  resetPasswordSchema,
  type ResetPasswordModel,
} from '../form-schemas';
import { createCooldown } from '../shared/cooldown';
import { takeTokenFromHash } from '../shared/fragment-token';
import { LinkExpired } from '../link-expired/link-expired';
import { AuthLayout } from '../shared/auth-layout';
import { ScreenHeading } from '../shared/screen-heading';

type ResetState = 'checking' | 'form' | 'done' | 'expired';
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
  ],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideEye,
      lucideEyeOff,
      lucideLoaderCircle,
      lucideLock,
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
    { submission: { action: () => this.save() } },
  );

  constructor() {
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
      await this.store.checkResetPassword(token);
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
  protected readonly recovery = signal<boolean>(false);
  protected readonly code = signal<string>('');
  protected readonly codeError = signal<AuthKey | null>(null);
  /** 429 TOO_MANY_ATTEMPTS: the code cannot be tried until the countdown ends. */
  protected readonly lockout = createCooldown();

  protected readonly canSubmit = computed(
    () =>
      this.rules().every((rule) => rule.met) &&
      !this.mismatch() &&
      this.model().confirmPassword !== '' &&
      (!this.needsCode() || this.code().trim() !== '') &&
      !this.lockout.active(),
  );

  protected readonly loginPath = APP_PATHS.login;
  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;

  protected error(name: ResetField): AuthKey | null {
    if (name === 'confirmPassword' && this.mismatch()) {
      return 'auth.errors.mismatch';
    }
    return fieldErrorKey(this.form[name](), isAuthKey, 'auth.errors.generic');
  }

  protected setCode(value: string): void {
    this.code.set(value);
    this.codeError.set(null);
  }

  protected toggleRecovery(): void {
    this.recovery.update((on) => !on);
    this.code.set('');
    this.codeError.set(null);
  }

  private async save(): Promise<ValidationError.WithOptionalFieldTree[]> {
    const token = this.linkToken();
    if (!token) {
      this.saved.set('expired');
      return [];
    }
    if (this.lockout.active()) return [];
    this.codeError.set(null);
    try {
      await this.store.resetPassword({
        token,
        password: this.model().password,
        ...(this.needsCode() ? { code: this.code().trim() } : {}),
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
        return [];
      }
      const failure = toAuthError(error);
      if (failure.code === 'tooManyAttempts') {
        this.lockout.start(failure.retryAfter);
        return [];
      }
      if (apiErrorCode(error) === 'INVALID_TWO_FACTOR_CODE') {
        this.codeError.set('auth.errors.wrongCode');
        return [];
      }
      const { fields } = toAuthError(error);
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
