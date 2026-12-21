import { Component, inject, input, type OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideCircleAlert,
  lucideLink2Off,
  lucideLoaderCircle,
} from '@ng-icons/lucide';
import { AuthStore, isInvalidAccountLink } from '@fr-tech/auth/data-access';
import type { AccountActionDto } from '@fr-tech/shared/util-api-contracts/identity/types';
import { apiErrorCode } from '@fr-tech/shared/util-config';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';

import { SUBMIT_CLASS } from '../field-classes';
import { AuthLayout } from '../shared/auth-layout';
import { ScreenHeading } from '../shared/screen-heading';
import { LocalDatePipe } from '@fr-tech/shared/util-i18n';

/** Which e-mail link the page answers (route data). */
export type AccountLinkKind = 'emailChange' | 'accountAction';

type LinkState = 'loading' | 'done' | 'taken' | 'expired' | 'error';

/**
 * `/confirm-email-change?token=` (D-U3) and `/confirm-account-action?token=`
 * (D-U8): the token works once, so it is sent once per visit. Both end every
 * session, so a signed-in browser drops its session afterwards.
 */
@Component({
  selector: 'app-account-link-page',
  imports: [
    LocalDatePipe,
    RouterLink,
    TranslocoDirective,
    NgIcon,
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
    }),
  ],
  templateUrl: './account-link-page.html',
  host: { class: 'contents' },
})
export class AccountLinkPage implements OnInit {
  private readonly store = inject(AuthStore);

  /** Query parameter from the e-mail link. */
  readonly token = input<string | undefined>(undefined);
  /** Route data. */
  readonly kind = input<AccountLinkKind>('emailChange');

  protected readonly state = signal<LinkState>('loading');
  protected readonly email = signal('');
  protected readonly action = signal<AccountActionDto | null>(null);
  protected readonly loginPath = APP_PATHS.login;
  protected readonly settingsPath = APP_PATHS.settings;
  protected readonly homePath = APP_PATHS.home;
  protected readonly submitClass = SUBMIT_CLASS;

  ngOnInit(): void {
    void this.confirm();
  }

  protected retry(): void {
    void this.confirm();
  }

  private async confirm(): Promise<void> {
    const token = this.token();
    if (!token) {
      this.state.set('expired');
      return;
    }
    this.state.set('loading');
    try {
      if (this.kind() === 'emailChange') {
        this.email.set(await this.store.confirmEmailChange(token));
      } else {
        this.action.set(await this.store.confirmAccountAction(token));
      }
      this.state.set('done');
      // Every session ended on the server: this browser is signed out too.
      if (this.store.isAuthenticated()) await this.store.refreshSession();
    } catch (error) {
      this.state.set(stateOf(error));
    }
  }
}

function stateOf(error: unknown): LinkState {
  if (isInvalidAccountLink(error)) return 'expired';
  if (apiErrorCode(error) === 'EMAIL_TAKEN') return 'taken';
  const status =
    typeof error === 'object' && error !== null && 'status' in error
      ? error.status
      : 0;
  // Network or 5xx: the token was probably not used, a retry may work.
  return typeof status === 'number' && (status === 0 || status >= 500)
    ? 'error'
    : 'expired';
}
