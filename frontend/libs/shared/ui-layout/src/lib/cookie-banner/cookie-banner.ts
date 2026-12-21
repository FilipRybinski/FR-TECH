import { Component, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCookie, lucideX } from '@ng-icons/lucide';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardButtonComponent } from '@zard/components/button';
import { ZardSwitchComponent } from '@zard/components/switch';

/**
 * Cookie banner, as most sites have it: a card in the bottom corner until the
 * visitor decides ("Akceptuj wszystkie", "Tylko niezbędne", "Ustawienia"),
 * not blocking the page. "Ustawienia" (also from the footer and /terms) shows
 * the categories: necessary (always on), functional (switch), analytics and
 * marketing (not used). Mounted once in the app root.
 */
@Component({
  selector: 'app-cookie-banner',
  imports: [
    RouterLink,
    TranslocoDirective,
    NgIcon,
    ZardButtonComponent,
    ZardSwitchComponent,
  ],
  viewProviders: [provideIcons({ lucideCookie, lucideX })],
  host: { '(document:keydown.escape)': 'closeSettings()' },
  template: `
    @if (consent.visible()) {
      <section
        *transloco="let t"
        role="region"
        [attr.aria-label]="t('cookies.label')"
        data-testid="cookie-banner"
        class="fixed inset-x-3 bottom-3 z-50 max-h-[calc(100dvh-24px)] overflow-y-auto rounded-2xl border border-border bg-card p-5 text-card-foreground shadow-card-strong sm:inset-x-auto sm:start-5 sm:bottom-5 sm:w-[440px]"
      >
        <div class="flex items-start gap-3">
          <span
            class="flex size-10 flex-none items-center justify-center rounded-xl bg-accent text-brand"
            aria-hidden="true"
          >
            <ng-icon name="lucideCookie" size="20" />
          </span>
          <div class="flex min-w-0 flex-1 flex-col gap-1.5">
            <h2 class="m-0 text-base font-semibold">
              {{
                consent.settingsOpen()
                  ? t('cookies.settingsTitle')
                  : t('cookies.title')
              }}
            </h2>
            <p class="m-0 text-sm leading-relaxed text-muted-foreground">
              {{
                consent.settingsOpen()
                  ? t('cookies.settingsText')
                  : t('cookies.text')
              }}
              <a
                [routerLink]="termsPath"
                fragment="cookies"
                class="font-medium text-brand underline-offset-4 hover:underline"
                >{{ t('cookies.policy') }}</a
              >
            </p>
          </div>
          @if (consent.settingsOpen() && consent.consent()) {
            <button
              type="button"
              class="-me-2 -mt-2 flex size-10 flex-none items-center justify-center rounded-lg text-muted-foreground hover:bg-accent hover:text-foreground"
              [attr.aria-label]="t('cookies.close')"
              (click)="closeSettings()"
            >
              <ng-icon name="lucideX" size="18" aria-hidden="true" />
            </button>
          }
        </div>

        @if (consent.settingsOpen()) {
          <ul class="m-0 mt-4 flex list-none flex-col gap-2 p-0">
            <li class="rounded-xl border border-border bg-soft p-3.5">
              <div class="flex items-center justify-between gap-3">
                <span class="text-sm font-semibold">{{
                  t('cookies.categories.necessary.title')
                }}</span>
                <span class="text-xs font-medium text-muted-foreground">{{
                  t('cookies.alwaysOn')
                }}</span>
              </div>
              <p
                class="m-0 mt-1 text-[0.8125rem] leading-relaxed text-muted-foreground"
              >
                {{ t('cookies.categories.necessary.text') }}
              </p>
            </li>
            <li class="rounded-xl border border-border bg-soft p-3.5">
              <div class="flex items-center justify-between gap-3">
                <span class="text-sm font-semibold">{{
                  t('cookies.categories.functional.title')
                }}</span>
                <z-switch
                  zId="cookie-functional-switch"
                  [(zChecked)]="functional"
                  ><span class="sr-only">{{
                    t('cookies.categories.functional.title')
                  }}</span></z-switch
                >
              </div>
              <p
                class="m-0 mt-1 text-[0.8125rem] leading-relaxed text-muted-foreground"
              >
                {{ t('cookies.categories.functional.text') }}
              </p>
            </li>
            <li class="rounded-xl border border-dashed border-border p-3.5">
              <div class="flex items-center justify-between gap-3">
                <span class="text-sm font-semibold">{{
                  t('cookies.categories.analytics.title')
                }}</span>
                <span class="text-xs font-medium text-muted-foreground">{{
                  t('cookies.notUsed')
                }}</span>
              </div>
              <p
                class="m-0 mt-1 text-[0.8125rem] leading-relaxed text-muted-foreground"
              >
                {{ t('cookies.categories.analytics.text') }}
              </p>
            </li>
          </ul>
        }

        <div class="mt-4 flex flex-wrap gap-2">
          @if (consent.settingsOpen()) {
            <button
              z-button
              type="button"
              class="h-10 flex-1 rounded-[10px] font-semibold"
              data-testid="cookie-save"
              (click)="consent.save(functional())"
            >
              {{ t('cookies.save') }}
            </button>
            <button
              z-button
              zType="outline"
              type="button"
              class="h-10 flex-1 rounded-[10px] font-semibold"
              (click)="consent.acceptAll()"
            >
              {{ t('cookies.acceptAll') }}
            </button>
          } @else {
            <button
              z-button
              type="button"
              class="h-10 flex-1 rounded-[10px] font-semibold"
              data-testid="cookie-accept-all"
              (click)="consent.acceptAll()"
            >
              {{ t('cookies.acceptAll') }}
            </button>
            <button
              z-button
              zType="outline"
              type="button"
              class="h-10 flex-1 rounded-[10px] font-semibold"
              data-testid="cookie-necessary-only"
              (click)="consent.acceptNecessaryOnly()"
            >
              {{ t('cookies.necessaryOnly') }}
            </button>
            <button
              z-button
              zType="ghost"
              type="button"
              class="h-10 w-full rounded-[10px] font-medium text-muted-foreground"
              data-testid="cookie-settings"
              (click)="consent.openSettings()"
            >
              {{ t('cookies.settings') }}
            </button>
          }
        </div>
      </section>
    }
  `,
})
export class CookieBanner {
  protected readonly consent = inject(CookieConsentStore);
  protected readonly termsPath = APP_PATHS.terms;
  /** The switch in the settings; starts from the stored choice (off when there is none: no pre-ticked consent). */
  protected readonly functional = signal(false);

  constructor() {
    effect(() => {
      if (this.consent.settingsOpen()) {
        this.functional.set(this.consent.consent()?.functional ?? false);
      }
    });
  }

  protected closeSettings(): void {
    this.consent.closeSettings();
  }
}
