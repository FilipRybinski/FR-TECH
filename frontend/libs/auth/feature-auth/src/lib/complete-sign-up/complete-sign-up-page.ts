import { DOCUMENT } from '@angular/common';
import {
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  signal,
} from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  validate,
  validateStandardSchema,
} from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideCircleAlert,
  lucideEye,
  lucideEyeOff,
  lucideLink2Off,
  lucideLock,
} from '@ng-icons/lucide';
import {
  AuthStore,
  isInvalidAccountLink,
  isTermsChanged,
  toAuthError,
} from '@myapp/auth/data-access';
import { fieldErrorKey } from '@myapp/shared/util-i18n';
import { APP_PATHS, TERMS_VERSION } from '@myapp/shared/util-models';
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
import {
  PASSWORD_RULES,
  resetPasswordSchema,
  type ResetPasswordModel,
} from '../form-schemas';
import { AuthLayout } from '../shared/auth-layout';
import { ScreenHeading } from '../shared/screen-heading';
import { TermsReload } from '../shared/terms-reload';

/** Screens 35 (password), 36 (Terms), 37 (done), 38 (link unavailable), 40 (activation failed). */
export type CompleteSignUpState =
  'password' | 'confirm' | 'done' | 'unavailable' | 'failed';

/**
 * Reads the token from the `#token=…` fragment of the e-mail link and removes
 * it from the address bar and from `history.state` at once. Never stored or
 * logged: only this variable keeps it (SPEC § 4.4c).
 */
function takeTokenFromHash(document: Document): string | null {
  const win = document.defaultView;
  if (!win) return null;
  const token = new URLSearchParams(win.location.hash.replace(/^#/, '')).get(
    'token',
  );
  if (win.location.hash) {
    win.history.replaceState(
      null,
      '',
      win.location.pathname + win.location.search,
    );
  }
  return token ? token : null;
}

/**
 * /complete-sign-up#token=…: step 2 (password, no request) and step 3 (Terms,
 * then `SignUp/Complete`). Opening the page alone changes nothing on the
 * server. Password and token live only in this tab's memory; a refresh, back
 * or a copied address shows "Link jest niedostępny".
 */
@Component({
  selector: 'app-complete-sign-up-page',
  imports: [
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardCheckboxComponent,
    ZardInputComponent,
    AuthLayout,
    ScreenHeading,
  ],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideCircleAlert,
      lucideEye,
      lucideEyeOff,
      lucideLink2Off,
      lucideLock,
    }),
  ],
  templateUrl: './complete-sign-up-page.html',
  host: { class: 'contents', '(window:pagehide)': 'clear()' },
})
export class CompleteSignUpPage {
  private readonly store = inject(AuthStore);
  private readonly document = inject(DOCUMENT);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly termsReload = inject(TermsReload);

  private token: string | null = takeTokenFromHash(this.document);

  protected readonly state = signal<CompleteSignUpState>(
    this.token ? 'password' : 'unavailable',
  );

  private readonly model = signal<ResetPasswordModel>({
    password: '',
    confirmPassword: '',
  });
  protected readonly form = form(this.model, (path) => {
    validateStandardSchema(path, resetPasswordSchema);
    validate(path.confirmPassword, ({ value, valueOf }) =>
      value() && value() !== valueOf(path.password)
        ? { kind: 'mismatch', message: 'auth.errors.mismatch' }
        : undefined,
    );
  });

  protected readonly showPassword = signal<boolean>(false);
  private readonly termsModel = signal<{ terms: boolean }>({ terms: false });
  protected readonly termsForm = form(this.termsModel);
  protected readonly termsError = signal<boolean>(false);
  protected readonly submitting = signal<boolean>(false);
  protected readonly serverPasswordError = signal<boolean>(false);

  protected readonly rules = computed(() =>
    PASSWORD_RULES.map((rule) => ({
      label: rule.label,
      met: rule.test(this.model().password),
    })),
  );
  protected readonly mismatch = computed(() => {
    const { password, confirmPassword } = this.model();
    return confirmPassword !== '' && confirmPassword !== password;
  });
  protected readonly canContinue = computed(
    () =>
      this.rules().every((rule) => rule.met) &&
      !this.mismatch() &&
      this.model().confirmPassword !== '',
  );

  protected readonly loginPath = APP_PATHS.login;
  protected readonly registerPath = APP_PATHS.register;
  protected readonly termsPath = APP_PATHS.terms;
  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;

  constructor() {
    // The "not accepted" message goes away as soon as the box is ticked.
    effect(() => {
      if (this.termsModel().terms) this.termsError.set(false);
    });
    // After a screen change the focus goes to the heading (screen readers announce it).
    effect(() => {
      this.state();
      setTimeout(() =>
        this.host.nativeElement.querySelector<HTMLElement>('h1')?.focus(),
      );
    });
  }

  protected error(name: keyof ResetPasswordModel): AuthKey | null {
    if (name === 'confirmPassword' && this.mismatch()) {
      return 'auth.errors.mismatch';
    }
    return fieldErrorKey(this.form[name](), isAuthKey, 'auth.errors.generic');
  }

  /** Token and password out of memory (success, dead link, leaving the page). */
  protected clear(): void {
    this.token = null;
    this.model.set({ password: '', confirmPassword: '' });
    this.termsModel.set({ terms: false });
  }

  /** Step 2 → 3: nothing is sent. */
  protected next(): void {
    if (!this.canContinue() || !this.token) return;
    this.serverPasswordError.set(false);
    this.state.set('confirm');
  }

  protected back(): void {
    this.state.set('password');
  }

  protected async create(): Promise<void> {
    const token = this.token;
    if (this.submitting() || !token) return;
    if (!this.termsModel().terms) {
      this.termsError.set(true);
      return;
    }
    this.termsError.set(false);
    this.submitting.set(true);
    try {
      await this.store.completeSignUp({
        token,
        password: this.model().password,
        acceptTerms: true,
        termsVersion: TERMS_VERSION,
      });
      this.clear();
      this.state.set('done');
    } catch (error) {
      await this.fail(error);
    } finally {
      this.submitting.set(false);
    }
  }

  protected retry(): void {
    this.state.set(this.token ? 'confirm' : 'unavailable');
  }

  private async fail(error: unknown): Promise<void> {
    if (isInvalidAccountLink(error)) {
      this.clear();
      this.state.set('unavailable');
      return;
    }
    if (isTermsChanged(error)) {
      await this.reloadForNewTerms();
      return;
    }
    const { fields } = toAuthError(error);
    if (fields.password) {
      this.serverPasswordError.set(true);
      this.state.set('password');
      return;
    }
    // 503 / network / 429: the account may exist after a lost answer; a new link then
    // yields the "Masz już konto" message (screen 40).
    this.state.set('failed');
  }

  /** 409 TERMS_CHANGED: token and password out of memory first, then new version and reload. */
  private async reloadForNewTerms(): Promise<void> {
    this.clear();
    if (await this.termsReload.prepare()) {
      this.termsReload.reload();
    } else {
      this.state.set('failed');
    }
  }
}
