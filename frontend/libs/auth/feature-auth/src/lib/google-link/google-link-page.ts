import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  computed,
  ElementRef,
  inject,
  type OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowRight,
  lucideCheck,
  lucideClock,
  lucideEye,
  lucideEyeOff,
  lucideKeyRound,
  lucideLink,
  lucideLoaderCircle,
  lucideLock,
  lucideMail,
  lucideShieldCheck,
} from '@ng-icons/lucide';
import {
  AuthStore,
  GoogleLinkApi,
  toAuthError,
  type SignInResult,
} from '@fr-tech/auth/data-access';
import { apiErrorCode } from '@fr-tech/shared/util-config';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import {
  CENTER_LINK_CLASS,
  ERROR_CLASS,
  FIELD_CLASS,
  HEADING_CLASS,
  LABEL_CLASS,
  PROVIDER_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { AuthAlert } from '../shared/auth-alert';
import { AuthLayout } from '../shared/auth-layout';
import { keepOutOfSearch } from '../shared/noindex';
import { createCooldown } from '../shared/cooldown';

/**
 * Mockup group B: `loading`, `expired` (b7), `unavailable` (b8), `start` (b1), `code` (b2, b2e), `password` (b2p),
 * `second` (b3, b3e, b3b), `confirm` (b4, b4n), `working` (b5), `done` (b6).
 */
type LinkState =
  | 'loading'
  | 'expired'
  | 'unavailable'
  | 'start'
  | 'code'
  | 'password'
  | 'second'
  | 'confirm'
  | 'working'
  | 'done';

const APP_CODE = /^\d{6}$/;
const RECOVERY_CODE = /^[a-z0-9]{4}-?[a-z0-9]{4}$/i;

/** `a***@example.com`: enough to recognize the mailbox, not enough to read it out. */
function maskEmail(email: string): string {
  const at = email.lastIndexOf('@');
  return at < 1 ? email : `${email[0]}***${email.slice(at)}`;
}

/**
 * `/link-google`: Google signed in with an address that already has an account, so nothing is connected until the
 * owner signs in the usual way (e-mail code or password, then the second step). Only then does the server accept
 * `Confirm`: it checks that the session is newer than the request (docs/ARCHITECTURE.md D-U6, Security A1).
 */
@Component({
  selector: 'app-google-link-page',
  imports: [
    NgTemplateOutlet,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
    AuthAlert,
    AuthLayout,
  ],
  viewProviders: [
    provideIcons({
      lucideArrowRight,
      lucideCheck,
      lucideClock,
      lucideEye,
      lucideEyeOff,
      lucideKeyRound,
      lucideLink,
      lucideLoaderCircle,
      lucideLock,
      lucideMail,
      lucideShieldCheck,
    }),
  ],
  templateUrl: './google-link-page.html',
  host: { class: 'contents' },
})
export class GoogleLinkPage implements OnInit {
  private readonly store = inject(AuthStore);
  private readonly api = inject(GoogleLinkApi);
  private readonly router = inject(Router);
  private readonly input = viewChild('field', {
    read: ElementRef<HTMLElement>,
  });

  protected readonly state = signal<LinkState>('loading');
  protected readonly email = signal('');
  protected readonly hasPassword = signal(false);
  protected readonly masked = computed(() => maskEmail(this.email()));
  protected readonly initials = computed(() =>
    this.email().slice(0, 2).toUpperCase(),
  );

  /** The typed e-mail code, password or second-step code. */
  protected readonly value = signal('');
  protected readonly recovery = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly busy = signal(false);
  /** The last answer was wrong (b2e, b3e, wrong password). */
  protected readonly wrong = signal(false);
  /** The field was submitted incomplete. */
  protected readonly incomplete = signal(false);
  /** Something other than a wrong answer went wrong (network, blocked account). */
  protected readonly failed = signal(false);
  /** b4n: the connection itself failed; nothing was changed. */
  protected readonly confirmFailed = signal(false);
  protected readonly lockout = createCooldown(300);
  protected readonly resend = createCooldown();

  private challenge = '';

  protected readonly loginPath = APP_PATHS.login;
  protected readonly settingsPath = APP_PATHS.settingsSecurity;
  protected readonly googleStartUrl = '/Identity/Google/Start';
  protected readonly headingClass = HEADING_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;
  protected readonly providerClass = PROVIDER_CLASS;

  constructor() {
    keepOutOfSearch();
  }

  ngOnInit(): void {
    void this.load();
  }

  protected setValue(value: string): void {
    this.value.set(value);
    this.incomplete.set(false);
  }

  /** b1 "Zaloguj kodem z e-maila" and the links back to it. */
  protected chooseCode(): void {
    this.reset('code');
    void this.sendCode();
  }

  protected choosePassword(): void {
    this.reset('password');
    this.focusField();
  }

  protected toggleRecovery(): void {
    this.recovery.update((on) => !on);
    this.value.set('');
    this.wrong.set(false);
    this.incomplete.set(false);
    this.focusField();
  }

  protected resendCode(): void {
    if (this.resend.active()) return;
    this.wrong.set(false);
    this.value.set('');
    void this.sendCode();
    this.focusField();
  }

  protected async submit(): Promise<void> {
    if (this.busy() || this.lockout.active()) return;
    const state = this.state();
    const value = this.value().trim();
    const valid =
      state === 'code'
        ? APP_CODE.test(value.replace(/\s+/g, ''))
        : state === 'password'
          ? value.length > 0
          : this.recovery()
            ? RECOVERY_CODE.test(value.replace(/\s+/g, ''))
            : APP_CODE.test(value.replace(/\s+/g, ''));
    if (!valid) {
      this.incomplete.set(true);
      this.wrong.set(false);
      return;
    }
    this.busy.set(true);
    this.wrong.set(false);
    this.failed.set(false);
    try {
      const compact = value.replace(/\s+/g, '');
      const result =
        state === 'code'
          ? await this.store.loginWithCode({
              email: this.email(),
              code: compact,
              rememberMe: false,
              acceptTerms: false,
            })
          : state === 'password'
            ? await this.store.login({
                email: this.email(),
                password: this.value(),
                rememberMe: false,
              })
            : await this.store.completeTwoFactor(
                this.recovery()
                  ? { challenge: this.challenge, recoveryCode: compact }
                  : { challenge: this.challenge, code: compact },
              );
      this.afterSignIn(result);
    } catch (error) {
      this.signInFailed(error);
    } finally {
      this.busy.set(false);
    }
  }

  /** b4 "Połącz z Google" and b4n "Spróbuj ponownie". */
  protected async confirm(): Promise<void> {
    this.confirmFailed.set(false);
    this.state.set('working');
    try {
      await this.api.confirm();
      this.state.set('done');
    } catch (error) {
      const code = apiErrorCode(error);
      if (code === 'GOOGLE_LINK_EXPIRED') this.state.set('expired');
      else if (code === 'GOOGLE_LINK_UNAVAILABLE')
        this.state.set('unavailable');
      else {
        this.confirmFailed.set(true);
        this.state.set('confirm');
      }
    }
  }

  /** b4 "Nie teraz": the request is used up and the account stays as it was. */
  protected async decline(): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.decline();
    } catch {
      // The request expires by itself; the owner leaves either way.
    }
    await this.router.navigateByUrl(this.settingsPath);
  }

  private async load(): Promise<void> {
    try {
      const link = await this.api.get();
      if (link.state !== 'ready' || !link.email) {
        this.state.set(link.state === 'expired' ? 'expired' : 'unavailable');
        return;
      }
      this.email.set(link.email);
      this.hasPassword.set(link.hasPassword === true);
      this.state.set('start');
    } catch {
      this.state.set('unavailable');
    }
  }

  private reset(state: LinkState): void {
    this.state.set(state);
    this.value.set('');
    this.recovery.set(false);
    this.showPassword.set(false);
    this.wrong.set(false);
    this.incomplete.set(false);
    this.failed.set(false);
  }

  private async sendCode(): Promise<void> {
    this.resend.start();
    try {
      await this.store.requestSignInCode(this.email());
    } catch {
      // Same answer whatever happens; "Wyślij kod ponownie" is available after the wait.
    }
    this.focusField();
  }

  private afterSignIn(result: SignInResult): void {
    if (result.kind === 'signedIn') {
      this.reset('confirm');
      this.confirmFailed.set(false);
      return;
    }
    if (result.step.code === 'TWO_FACTOR_REQUIRED' && result.step.challenge) {
      this.challenge = result.step.challenge;
      this.reset('second');
      this.focusField();
      return;
    }
    // A deactivated or deleted account is reactivated on the sign-in page, not here.
    this.failed.set(true);
  }

  private signInFailed(error: unknown): void {
    const failure = toAuthError(error);
    if (failure.code === 'tooManyAttempts') {
      this.lockout.start(failure.retryAfter);
    } else if (
      failure.code === 'invalidCredentials' ||
      failure.code === 'generic' ||
      failure.code === null
    ) {
      this.wrong.set(true);
    } else {
      this.failed.set(true);
    }
  }

  private focusField(): void {
    setTimeout(() => this.input()?.nativeElement.focus(), 0);
  }
}
