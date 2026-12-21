import { DOCUMENT } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { form, FormField, FormRoot } from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideClock,
  lucideEye,
  lucideEyeOff,
  lucideLink2Off,
  lucideShieldCheck,
  lucideShieldOff,
} from '@ng-icons/lucide';
import {
  AuthStore,
  toAuthError,
  toTwoFactorDisableFailure,
} from '@fr-tech/auth/data-access';
import type {
  TwoFactorDisableCheckDto,
  TwoFactorDisablePendingDto,
} from '@fr-tech/shared/util-api-contracts/identity/types';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardInputComponent } from '@zard/components/input';

import type { AuthKey } from '../auth-keys';
import {
  CENTER_LINK_CLASS,
  ERROR_CLASS,
  FIELD_CLASS,
  LABEL_CLASS,
  LINK_CLASS,
  SUBMIT_CLASS,
} from '../field-classes';
import { AuthAlert } from '../shared/auth-alert';
import { AuthLayout } from '../shared/auth-layout';
import { createCooldown } from '../shared/cooldown';
import { takeTokenFromHash } from '../shared/fragment-token';
import { keepOutOfSearch } from '../shared/noindex';
import { ScreenHeading } from '../shared/screen-heading';
import { AdminContact } from '@fr-tech/shared/ui';
import { LocalDatePipe } from '@fr-tech/shared/util-i18n';

/**
 * Mockups a8 (trusted browser) / a8u (unknown browser) = `ask`, a8e = `ask` with a network failure, a8w = `done`,
 * a8c = `cancelled`, a8d = `disabled`, plus the dead-link, cooldown and "not available" screens. a8c and a8d come from real
 * flows: "Anuluj prośbę" on `done`, or opening the same mail link again once the request was cancelled or carried out (the
 * check of a used link answers with the outcome of its request).
 */
type DisableState =
  | 'checking'
  | 'ask'
  | 'done'
  | 'cancelled'
  | 'disabled'
  | 'unavailable'
  | 'cooldown'
  | 'off'
  | 'checkFailed';

/**
 * /disable-two-factor#token=…: the mailbox link of "Nie mam dostępu do drugiego kroku". Opening it changes nothing;
 * the button sends the request. The password is optional: with it from a trusted browser the wait is 72 hours, without it
 * (or without a password on the account) 14 days; the server decides the deadline. The token lives only in this tab's
 * memory (it stays after the request only to cancel it: a used link can do nothing else), so a reload shows "Link jest
 * niedostępny" like the registration link, and opening the mail link again shows the outcome of its request.
 */
@Component({
  selector: 'app-disable-two-factor-page',
  imports: [
    AdminContact,
    LocalDatePipe,
    AuthAlert,
    FormField,
    FormRoot,
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardInputComponent,
    AuthLayout,
    ScreenHeading,
  ],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideClock,
      lucideEye,
      lucideEyeOff,
      lucideLink2Off,
      lucideShieldCheck,
      lucideShieldOff,
    }),
  ],
  templateUrl: './disable-two-factor-page.html',
  host: { class: 'contents', '(window:pagehide)': 'clear()' },
})
export class DisableTwoFactorPage {
  private readonly store = inject(AuthStore);
  private readonly document = inject(DOCUMENT);
  private token: string | null = takeTokenFromHash(this.document);

  protected readonly state = signal<DisableState>(
    this.token ? 'checking' : 'unavailable',
  );
  /** The panel of the mockup: "Czas na reakcję" while it is open, "Gotowe" once the request is cancelled or carried out. */
  protected readonly intro = computed<'wait' | 'done'>(() =>
    this.state() === 'cancelled' || this.state() === 'disabled'
      ? 'done'
      : 'wait',
  );
  /** The account address as the server masks it (a***@example.com), for the "we sent a message" lines. */
  protected readonly maskedEmail = signal<string | null>(null);
  /** The configured address of "Napisz do administratora"; null hides the link (the page then says how long the answer takes). */
  protected readonly adminEmail = signal<string | null>(null);
  protected readonly cancelling = signal<boolean>(false);
  protected readonly cancelFailed = signal<boolean>(false);
  /** The link check: a trusted browser + an account password mean the short wait (72 h) and the password field. */
  protected readonly trusted = signal<boolean>(false);
  /** The request could not reach the server (a8e): nothing was changed, the user can retry. */
  protected readonly netError = signal<boolean>(false);
  protected readonly pending = signal<TwoFactorDisablePendingDto | null>(null);
  protected readonly showPassword = signal<boolean>(false);
  protected readonly serverError = signal<AuthKey | null>(null);
  /** 429 TOO_MANY_ATTEMPTS: the password cannot be tried until the countdown ends. */
  protected readonly lockout = createCooldown();

  private readonly model = signal({ password: '' });
  protected readonly form = form(this.model, () => undefined, {
    submission: {
      action: async () => {
        await this.send();
        return undefined;
      },
    },
  });

  protected readonly loginPath = APP_PATHS.login;
  protected readonly forgotPath = APP_PATHS.forgotPassword;
  protected readonly fieldClass = FIELD_CLASS;
  protected readonly labelClass = LABEL_CLASS;
  protected readonly errorClass = ERROR_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;
  protected readonly linkClass = LINK_CLASS;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;

  constructor() {
    keepOutOfSearch();
    if (this.state() === 'checking') void this.check();
    void this.store.adminContact().then(
      (email) => this.adminEmail.set(email),
      () => this.adminEmail.set(null),
    );
  }

  /** Reads the trust of this browser from the server before the user decides (the link is not used up). */
  protected async check(): Promise<void> {
    const token = this.token;
    if (!token) return;
    this.state.set('checking');
    try {
      const result = await this.store.checkTwoFactorDisable(token);
      this.trusted.set(result.trustedBrowser && result.passwordRequired);
      this.apply(result);
    } catch (error) {
      switch (toTwoFactorDisableFailure(error)) {
        case 'invalidLink':
          this.clear();
          this.state.set('unavailable');
          break;
        case 'unavailable':
          this.clear();
          this.state.set('off');
          break;
        default:
          this.state.set('checkFailed');
      }
    }
  }

  /** The screen of an answer of the server: the link asks, or its request is pending, cancelled or carried out. */
  private apply(result: TwoFactorDisableCheckDto): void {
    this.maskedEmail.set(result.maskedEmail);
    switch (result.state) {
      case 'pending':
        this.pending.set(result.pending);
        this.state.set(result.pending ? 'done' : 'unavailable');
        break;
      case 'cancelled':
        this.finish('cancelled');
        break;
      case 'disabled':
        this.finish('disabled');
        break;
      default:
        this.state.set('ask');
    }
  }

  private finish(state: 'cancelled' | 'disabled'): void {
    this.clear();
    this.state.set(state);
  }

  /** Token and password out of memory (a final screen, dead link, leaving the page). */
  protected clear(): void {
    this.token = null;
    this.model.set({ password: '' });
  }

  /** "Anuluj prośbę" (a8w): the pending request stays as it was started, nothing else changes; the answer is a8c. */
  protected async cancel(): Promise<void> {
    const token = this.token;
    if (!token || this.cancelling()) return;
    this.cancelling.set(true);
    this.cancelFailed.set(false);
    try {
      this.apply(await this.store.cancelTwoFactorDisableByLink(token));
    } catch (error) {
      if (toTwoFactorDisableFailure(error) === 'invalidLink') {
        this.clear();
        this.state.set('unavailable');
      } else {
        this.cancelFailed.set(true);
      }
    } finally {
      this.cancelling.set(false);
    }
  }

  private async send(): Promise<void> {
    const token = this.token;
    if (!token || this.lockout.active()) return;
    this.serverError.set(null);
    this.netError.set(false);
    const password = this.model().password;
    try {
      const status = await this.store.startTwoFactorDisable({
        token,
        ...(password ? { password } : {}),
      });
      this.pending.set(status.pending);
      this.maskedEmail.set(status.maskedEmail);
      // The password goes out of memory at once; the used link stays only to cancel the request.
      this.model.set({ password: '' });
      this.state.set('done');
    } catch (error) {
      this.showError(error);
    }
  }

  private showError(error: unknown): void {
    switch (toTwoFactorDisableFailure(error)) {
      case 'invalidLink':
        this.clear();
        this.state.set('unavailable');
        break;
      case 'invalidPassword':
        // The link is not used up by a wrong password: the user may try again.
        this.serverError.set('auth.disable.wrongPassword');
        break;
      case 'cooldown':
        this.clear();
        this.state.set('cooldown');
        break;
      case 'tooManyAttempts':
        this.lockout.start(toAuthError(error).retryAfter);
        break;
      case 'unavailable':
        this.clear();
        this.state.set('off');
        break;
      default:
        if (toAuthError(error).code === 'unexpected') this.netError.set(true);
        else this.serverError.set('auth.errors.generic');
    }
  }
}
