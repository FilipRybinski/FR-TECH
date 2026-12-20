import { DOCUMENT } from '@angular/common';
import { Component, inject, type OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideCircleAlert,
  lucideLink2Off,
  lucideLoaderCircle,
  lucideShieldAlert,
} from '@ng-icons/lucide';
import { AuthStore, toTwoFactorDisableFailure } from '@myapp/auth/data-access';
import { APP_PATHS } from '@myapp/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { CENTER_LINK_CLASS, SUBMIT_CLASS } from '../field-classes';
import { AuthAlert } from '../shared/auth-alert';
import { AuthLayout } from '../shared/auth-layout';
import { takeTokenFromHash } from '../shared/fragment-token';
import { keepOutOfSearch } from '../shared/noindex';
import { ScreenHeading } from '../shared/screen-heading';
import { LocalDatePipe } from '@myapp/shared/util-i18n';

/** Mockups D5 (confirm), D6 (done), D7 (expired or used). */
type NotMeState = 'checking' | 'confirm' | 'done' | 'expired' | 'error';

/**
 * /not-me#token=…: the "To nie ja" button of the notification e-mails. Opening the page only checks the link (nothing
 * changes: a mail preview must not trigger the action); the button secures the account. The token stays in this
 * tab's memory only.
 */
@Component({
  selector: 'app-not-me-page',
  imports: [
    LocalDatePipe,
    AuthAlert,
    RouterLink,
    TranslocoDirective,
    ZardButtonComponent,
    AuthLayout,
    ScreenHeading,
  ],
  viewProviders: [
    provideIcons({
      lucideCheck,
      lucideCircleAlert,
      lucideLink2Off,
      lucideLoaderCircle,
      lucideShieldAlert,
    }),
  ],
  templateUrl: './not-me-page.html',
  host: { class: 'contents', '(window:pagehide)': 'clear()' },
})
export class NotMePage implements OnInit {
  private readonly store = inject(AuthStore);
  private token: string | null = takeTokenFromHash(inject(DOCUMENT));

  protected readonly state = signal<NotMeState>('checking');
  /** The link stops working at this moment (ISO). */
  protected readonly expiresAt = signal<string | null>(null);
  protected readonly sending = signal<boolean>(false);
  protected readonly loginPath = APP_PATHS.login;
  protected readonly forgotPath = APP_PATHS.forgotPassword;
  protected readonly centerLinkClass = CENTER_LINK_CLASS;
  protected readonly submitClass = SUBMIT_CLASS;

  constructor() {
    keepOutOfSearch();
  }

  ngOnInit(): void {
    void this.check();
  }

  protected clear(): void {
    this.token = null;
  }

  protected retry(): void {
    void this.check();
  }

  private async check(): Promise<void> {
    const token = this.token;
    if (!token) {
      this.state.set('expired');
      return;
    }
    this.state.set('checking');
    try {
      this.expiresAt.set(await this.store.checkTwoFactorDisableNotMe(token));
      this.state.set('confirm');
    } catch (error) {
      this.state.set(stateOf(error));
    }
  }

  protected async secure(): Promise<void> {
    const token = this.token;
    if (!token || this.sending()) return;
    this.sending.set(true);
    try {
      await this.store.confirmTwoFactorDisableNotMe(token);
      this.clear();
      this.state.set('done');
    } catch (error) {
      const next = stateOf(error);
      if (next === 'expired') this.clear();
      this.state.set(next);
    } finally {
      this.sending.set(false);
    }
  }
}

function stateOf(error: unknown): NotMeState {
  // Network or 5xx: the link was probably not used, a retry may work.
  return toTwoFactorDisableFailure(error) === 'invalidLink'
    ? 'expired'
    : 'error';
}
