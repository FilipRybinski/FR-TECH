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
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideUnlink } from '@ng-icons/lucide';
import { AuthApi, AuthStore } from '@fr-tech/auth/data-access';
import {
  accountQueryOptions,
  sessionsQueryOptions,
} from '@fr-tech/account/data-access';
import { SkeletonList, SkeletonPage } from '@fr-tech/shared/ui';
import { injectQuery } from '@tanstack/angular-query';
import { ZardButtonComponent } from '@zard/components/button';

import { SettingsActions } from '../actions/settings-actions';
import {
  isReauthContext,
  ReauthFlow,
  type ReauthContext,
} from '../reauth/reauth-flow';
import type { SettingsKey } from '../settings-keys';
import { TrustedBrowsers } from './trusted-browsers';
import { LocalDatePipe } from '@fr-tech/shared/util-i18n';

/**
 * Settings → Bezpieczeństwo. Password, two-step verification, Google and sessions. The
 * Google linking flow comes back with `?google=linked|failed`.
 */
@Component({
  selector: 'app-security-page',
  imports: [
    LocalDatePipe,
    SkeletonList,
    NgIcon,
    SkeletonPage,
    TranslocoDirective,
    TrustedBrowsers,
    ZardButtonComponent,
  ],
  viewProviders: [provideIcons({ lucideUnlink })],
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
  /** "On this page": only the cards that are on screen, in document order. */
  protected shortcutLinks(
    twoFactorEnabled: boolean | undefined,
  ): readonly { id: string; label: SettingsKey }[] {
    return [
      { id: 'st-password', label: 'settings.flow.passwordHeading' },
      { id: 'st-two-factor', label: 'settings.flow.twoFactor' },
      ...(twoFactorEnabled
        ? [{ id: 'st-trusted', label: 'settings.trusted.heading' } as const]
        : []),
      { id: 'st-google', label: 'settings.security.googleHeading' },
      { id: 'st-sessions', label: 'settings.flow.sessions' },
    ];
  }

  /** Jumps to a card heading and moves focus there (no URL change). */
  protected goTo(event: Event, id: string, menu: HTMLDetailsElement): void {
    event.preventDefault();
    const heading = document.getElementById(id);
    if (!heading) return;
    menu.open = false;
    heading.scrollIntoView({
      block: 'start',
      behavior: window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
        ? 'auto'
        : 'smooth',
    });
    heading.focus({ preventScroll: true });
  }

  protected readonly hasOtherSessions = computed(
    () => this.sessions.data()?.some((device) => !device.current) ?? false,
  );
  private readonly auth = inject(AuthStore);
  private readonly reauth = inject(ReauthFlow);

  protected readonly googleAvailable = signal(false);
  protected readonly googleResult =
    inject(ActivatedRoute).snapshot.queryParamMap.get('google');
  /** Already connected (also right after signing up with Google). */
  protected readonly googleLinked = computed(
    () =>
      this.account.data()?.google.linked ??
      this.auth.user()?.googleLinked === true,
  );

  private readonly query = inject(ActivatedRoute).snapshot.queryParamMap;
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
    void this.handleReauthReturn();
    void inject(AuthApi)
      .googleAvailable()
      .then((available) => this.googleAvailable.set(available));
  }

  /** "Połącz z Google" starts with the confirmation window (c10: link). */
  protected async connectGoogle(): Promise<void> {
    if (await this.reauth.require('link')) this.goToGoogle();
  }

  private goToGoogle(): void {
    location.assign('/Identity/Google/Start?link=true');
  }

  /** The way back from Google confirmation: `?reauth=done|second|failed|unavailable|required&ctx=…`. */
  private async handleReauthReturn(): Promise<void> {
    const result = this.query.get('reauth');
    const ctx = this.query.get('ctx');
    if (!result) return;
    const context: ReauthContext | null = isReauthContext(ctx) ? ctx : null;
    if (result === 'required') {
      await this.connectGoogle();
      return;
    }
    if (result === 'unavailable' || !context) {
      this.actions.notify('settings.reauth.failed');
      return;
    }
    const confirmed =
      result === 'failed'
        ? await this.reauth.require(context, 'googleWrong')
        : result === 'second'
          ? await this.reauth.require(context, 'second')
          : result === 'done';
    if (!confirmed) return;
    if (result === 'done') this.reauth.announceConfirmed();
    this.resume(context);
  }

  private resume(context: ReauthContext): void {
    if (context === 'link') this.goToGoogle();
    else if (context === 'email')
      this.actions.open('email', {
        currentEmail: this.account.data()?.email ?? '',
      });
    else if (context === 'del')
      this.actions.open('delete', {
        hasPassword: this.account.data()?.hasPassword !== false,
      });
    else if (context === 'dis') this.actions.open('unlink');
  }
}
