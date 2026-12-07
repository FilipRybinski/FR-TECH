import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validateStandardSchema,
} from '@angular/forms/signals';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEye, lucideEyeOff } from '@ng-icons/lucide';
import {
  type AccountBlock,
  AuthApi,
  AuthStore,
  toAuthError,
} from '@myapp/auth/data-access';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { APP_PATHS } from '@myapp/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardCheckboxComponent } from '@zard/components/checkbox';
import { ZardInputComponent } from '@zard/components/input';

import { type AuthKey, isAuthKey } from '../auth-keys';
import {
  ERROR_CLASS,
  FIELD_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { loginSchema, type LoginModel } from '../form-schemas';
import { createCooldown } from '../shared/cooldown';
import { InboxStatus } from '../shared/inbox-status';

export const REMEMBERED_LOGIN_EMAIL = 'myapp.login.email';

function readRememberedEmail(): string {
  try {
    return globalThis.localStorage?.getItem(REMEMBERED_LOGIN_EMAIL) ?? '';
  } catch {
    return '';
  }
}

function updateRememberedEmail(email: string | null): void {
  try {
    if (email) {
      globalThis.localStorage?.setItem(REMEMBERED_LOGIN_EMAIL, email);
    } else {
      globalThis.localStorage?.removeItem(REMEMBERED_LOGIN_EMAIL);
    }
  } catch {
    // Storage may be disabled by the browser. The session still works.
  }
}

type LoginField = 'email' | 'password';

@Component({
  selector: 'app-login-form',
  imports: [
    DatePipe,
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardCheckboxComponent,
    ZardInputComponent,
    InboxStatus,
  ],
  viewProviders: [provideIcons({ lucideEye, lucideEyeOff })],
  templateUrl: './login-form.html',
})
export class LoginForm {
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);
  protected readonly googleAvailable = signal(false);
  protected readonly googleTerms = signal(false);
  protected readonly googleTermsField = form(this.googleTerms);
  private readonly googleAttempted = signal(false);
  /** Shown after a click on "Sign in with Google" without the consent; hides once it is checked. */
  protected readonly googleTermsError = computed(
    () => this.googleAttempted() && !this.googleTerms(),
  );
  protected readonly googleFailed =
    inject(ActivatedRoute).snapshot.queryParamMap.get('google') === 'failed';

  constructor() {
    void inject(AuthApi)
      .googleAvailable()
      .then((available) => {
        this.googleAvailable.set(available);
      });
  }
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  /** The consent is required for every Google sign-in, so nobody has to guess when it matters. */
  protected startGoogle(event: Event): void {
    if (this.googleTerms()) return;
    event.preventDefault();
    this.googleAttempted.set(true);
    this.document.getElementById('google-login-terms')?.focus();
  }

  /** E-mail to prefill (e.g. right after registration). */
  readonly email = input<string>('');
  readonly loggedIn = output<void>();
  readonly switchToRegister = output<void>();

  /** Form data; starts again from the prefilled e-mail when it changes. */
  private readonly model = linkedSignal<LoginModel>(() => {
    const prefilledEmail = this.email();
    const rememberedEmail = readRememberedEmail();
    return {
      email: prefilledEmail || rememberedEmail,
      password: '',
      remember:
        !!rememberedEmail &&
        (!prefilledEmail || prefilledEmail === rememberedEmail),
    };
  });

  /** Signal Form validated by the Zod schema; submit runs only when valid. */
  protected readonly form = form(
    this.model,
    (path) => validateStandardSchema(path, loginSchema),
    {
      submission: {
        action: async () => {
          await this.signIn();
          return undefined;
        },
      },
    },
  );

  protected readonly showPassword = signal<boolean>(false);
  protected readonly serverError = signal<AuthKey | null>(null);
  /** 403 EmailNotConfirmed: the address to send a new confirmation link to. */
  protected readonly unconfirmedEmail = signal<string | null>(null);
  /** 403 ACCOUNT_BLOCKED: until when and why (if the administrator shows it). */
  protected readonly block = signal<AccountBlock | null>(null);
  /** A new confirmation link was sent ("Sprawdź skrzynkę"). */
  protected readonly confirmationSent = signal<boolean>(false);
  protected readonly resending = signal<boolean>(false);
  protected readonly cooldown = createCooldown();
  /** 429 TOO_MANY_ATTEMPTS: sign-in is locked for the address until the countdown ends (D-S3). */
  protected readonly lockout = createCooldown();

  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;
  protected readonly termsPath = APP_PATHS.terms;

  /** Translation key of the field's error, or null when none is shown. */
  protected error(name: LoginField): AuthKey | null {
    return fieldErrorKey(this.form[name](), isAuthKey, 'auth.errors.generic');
  }

  /** "Nie pamiętasz hasła?": the typed e-mail goes along in the navigation state. */
  protected forgotPassword(): void {
    void this.router.navigate([APP_PATHS.forgotPassword], {
      state: { email: this.model().email.trim() },
    });
  }

  protected inboxText(): string {
    return this.transloco.translate('auth.inbox.resentConfirm');
  }

  /** "Wyślij link ponownie" after a 403 EmailNotConfirmed. */
  protected async resendConfirmation(): Promise<void> {
    const email = this.unconfirmedEmail();
    if (!email || this.resending()) return;
    this.resending.set(true);
    try {
      await this.store.resendConfirmationEmail(email);
      this.confirmationSent.set(true);
      this.cooldown.start();
    } catch {
      // Shown by the global error snackbar.
    } finally {
      this.resending.set(false);
    }
  }

  private async signIn(): Promise<void> {
    this.serverError.set(null);
    this.unconfirmedEmail.set(null);
    this.block.set(null);
    this.confirmationSent.set(false);
    const { email, password, remember } = this.model();
    if (this.lockout.active()) return;
    try {
      await this.store.login({
        email: email.trim(),
        password,
        rememberMe: remember,
      });
      updateRememberedEmail(remember ? email.trim() : null);
      this.loggedIn.emit();
    } catch (error) {
      const { code, block, retryAfter } = toAuthError(error);
      switch (code) {
        case 'tooManyAttempts':
          this.lockout.start(retryAfter);
          break;
        case 'accountBlocked':
          this.block.set(block ?? { until: null, reason: null });
          break;
        case 'invalidCredentials':
          this.serverError.set('auth.errors.invalidCredentials');
          break;
        case 'emailNotConfirmed':
          this.unconfirmedEmail.set(email.trim());
          break;
        case 'unexpected':
          // Network / server error: already in the global snackbar.
          break;
        default:
          this.serverError.set('auth.errors.generic');
      }
    }
  }
}
