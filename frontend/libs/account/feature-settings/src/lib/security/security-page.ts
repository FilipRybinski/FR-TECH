import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { AuthApi, AuthStore } from '@myapp/auth/data-access';
import {
  accountQueryOptions,
  sessionsQueryOptions,
} from '@myapp/account/data-access';
import { SkeletonList, SkeletonPage } from '@myapp/shared/ui';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { SettingsActions } from '../actions/settings-actions';
import { TrustedBrowsers } from './trusted-browsers';
import { LocalDatePipe } from '@myapp/shared/util-i18n';

/**
 * Settings → Bezpieczeństwo. Password, two-step verification, Google and sessions. The
 * Google linking flow comes back with `?google=linked|failed`.
 */
@Component({
  selector: 'app-security-page',
  imports: [
    LocalDatePipe,
    SkeletonList,
    SkeletonPage,
    TranslocoDirective,
    TrustedBrowsers,
    ZardButtonComponent,
  ],
  templateUrl: './security-page.html',
  host: { class: 'flex flex-col gap-5' },
})
export class SecurityPage {
  protected readonly actions = inject(SettingsActions);
  protected readonly account = injectQuery(() =>
    accountQueryOptions(this.actions.api),
  );
  protected readonly sessions = injectQuery(() =>
    sessionsQueryOptions(this.actions.api),
  );
  protected readonly hasOtherSessions = computed(
    () => this.sessions.data()?.some((device) => !device.current) ?? false,
  );
  private readonly auth = inject(AuthStore);

  protected readonly googleAvailable = signal(false);
  protected readonly googleResult =
    inject(ActivatedRoute).snapshot.queryParamMap.get('google');
  /** Already connected (also right after signing up with Google). */
  protected readonly googleLinked = computed(
    () =>
      this.account.data()?.google.linked ??
      this.auth.user()?.googleLinked === true,
  );

  private readonly fragment = inject(ActivatedRoute).snapshot.fragment;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private focused = false;

  constructor() {
    // "Ustaw hasło" from the dashboard hint: the card appears after the account loads.
    effect(() => {
      if (this.focused || this.fragment !== 'password' || !this.account.data())
        return;
      this.focused = true;
      afterNextRender(
        () => {
          const card = this.host.nativeElement.querySelector('#password');
          if (!(card instanceof HTMLElement)) return;
          card.scrollIntoView({ block: 'start' });
          card.focus({ preventScroll: true });
        },
        { injector: this.injector },
      );
    });
    void inject(AuthApi)
      .googleAvailable()
      .then((available) => this.googleAvailable.set(available));
  }
}
