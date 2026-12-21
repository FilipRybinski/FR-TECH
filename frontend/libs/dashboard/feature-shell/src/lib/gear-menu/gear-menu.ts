import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideLogOut,
  lucideSettings,
  lucideSlidersHorizontal,
  lucideUserCog,
} from '@ng-icons/lucide';
import { AuthStore } from '@fr-tech/auth/data-access';
import { CookieConsentStore } from '@fr-tech/shared/state';
import { HeaderMenus } from '@fr-tech/shared/ui-layout';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { ZardAvatarComponent } from '@zard/components/avatar';

import { initials } from '../user-display';

const MENU_ID = 'gear';

/**
 * The gear of the panel top bar (SPEC § 4.9): account menu with the user,
 * "Preferencje" and "Wyloguj". Opening it closes the bell and the other way round
 * (HeaderMenus). Closes on Esc, a click outside or choosing an item.
 */
@Component({
  selector: 'app-gear-menu',
  imports: [RouterLink, TranslocoDirective, NgIcon, ZardAvatarComponent],
  viewProviders: [
    provideIcons({
      lucideLogOut,
      lucideSettings,
      lucideSlidersHorizontal,
      lucideUserCog,
    }),
  ],
  template: `
    <ng-container *transloco="let t">
      <button
        type="button"
        class="inline-flex size-11 flex-none items-center justify-center rounded-[10px] border border-border bg-card text-foreground outline-none hover:bg-accent focus-visible:ring-3 focus-visible:ring-ring/50"
        aria-haspopup="menu"
        [attr.aria-expanded]="open()"
        [attr.aria-label]="t('dashboard.gear.label')"
        (click)="menus.toggle(menuId)"
      >
        <ng-icon name="lucideSettings" size="20" aria-hidden="true" />
      </button>
      @if (open()) {
        <div
          role="menu"
          [attr.aria-label]="t('dashboard.gear.label')"
          class="absolute end-0 top-[calc(100%+10px)] z-50 w-[min(300px,calc(100vw-32px))] overflow-hidden rounded-[14px] border border-border bg-card text-sm text-card-foreground shadow-dropdown"
        >
          @if (user(); as u) {
            <div
              class="flex items-center gap-3 border-b border-border px-4 py-3.5"
            >
              <z-avatar [zFallback]="initials()" [zAlt]="u.email" />
              <div class="flex min-w-0 flex-col">
                <span class="truncate font-semibold">{{ u.email }}</span>
              </div>
            </div>
          }
          <div class="p-1.5">
            <a
              role="menuitem"
              [routerLink]="preferencesPath"
              class="flex min-h-12 items-center gap-3 rounded-lg px-2.5 py-2 outline-none hover:bg-accent focus-visible:bg-accent"
              (click)="menus.close(menuId)"
            >
              <span
                class="flex size-9 flex-none items-center justify-center rounded-[10px] bg-accent text-brand"
              >
                <ng-icon
                  name="lucideSlidersHorizontal"
                  size="18"
                  aria-hidden="true"
                />
              </span>
              <span class="flex flex-col">
                <span class="font-semibold">{{
                  t('dashboard.gear.preferences')
                }}</span>
                <span class="text-xs text-muted-foreground">{{
                  t('dashboard.gear.preferencesHint')
                }}</span>
              </span>
            </a>
            <a
              role="menuitem"
              [routerLink]="settingsPath"
              data-testid="gear-settings"
              class="flex min-h-12 items-center gap-3 rounded-lg px-2.5 py-2 outline-none hover:bg-accent focus-visible:bg-accent"
              (click)="menus.close(menuId)"
            >
              <span
                class="flex size-9 flex-none items-center justify-center rounded-[10px] bg-accent text-brand"
              >
                <ng-icon name="lucideUserCog" size="18" aria-hidden="true" />
              </span>
              <span class="flex flex-col">
                <span class="font-semibold">{{
                  t('dashboard.gear.settings')
                }}</span>
                <span class="text-xs text-muted-foreground">{{
                  t('dashboard.gear.settingsHint')
                }}</span>
              </span>
            </a>
          </div>
          <div
            role="group"
            [attr.aria-label]="t('nav.legalLabel')"
            class="border-t border-border p-1.5"
          >
            <a
              role="menuitem"
              [routerLink]="termsPath"
              data-testid="gear-terms"
              [class]="legalItemClass"
              (click)="menus.close(menuId)"
              >{{ t('nav.terms') }}</a
            >
            <a
              role="menuitem"
              [routerLink]="termsPath"
              fragment="privacy"
              data-testid="gear-privacy"
              [class]="legalItemClass"
              (click)="menus.close(menuId)"
              >{{ t('nav.privacy') }}</a
            >
            <button
              type="button"
              role="menuitem"
              data-testid="gear-cookies"
              [class]="legalItemClass"
              (click)="openCookieSettings()"
            >
              {{ t('nav.cookieSettings') }}
            </button>
          </div>
          <div class="border-t border-border p-1.5">
            <button
              type="button"
              role="menuitem"
              data-testid="gear-logout"
              class="flex min-h-12 w-full items-center gap-3 rounded-lg px-2.5 py-2 text-start outline-none hover:bg-accent focus-visible:bg-accent disabled:opacity-60"
              [disabled]="loggingOut()"
              (click)="logout()"
            >
              <span
                class="flex size-9 flex-none items-center justify-center rounded-[10px] bg-accent text-muted-foreground"
              >
                <ng-icon name="lucideLogOut" size="18" aria-hidden="true" />
              </span>
              <span class="font-semibold">{{
                t('dashboard.gear.logout')
              }}</span>
            </button>
          </div>
        </div>
      }
    </ng-container>
  `,
  host: {
    class: 'relative inline-flex',
    'data-header-menu': MENU_ID,
    '(document:keydown.escape)': 'menus.close(menuId)',
    '(document:click)': 'onDocumentClick($event)',
  },
})
export class GearMenu {
  protected readonly menus = inject(HeaderMenus);
  private readonly auth = inject(AuthStore);
  private readonly consent = inject(CookieConsentStore);

  protected readonly menuId = MENU_ID;
  protected readonly open = this.menus.isOpen(MENU_ID);
  protected readonly preferencesPath = APP_PATHS.preferences;
  protected readonly settingsPath = APP_PATHS.settings;
  protected readonly termsPath = APP_PATHS.terms;
  protected readonly legalItemClass =
    'flex min-h-11 w-full cursor-pointer items-center rounded-lg px-2.5 py-2 text-start font-medium text-muted-foreground outline-none hover:bg-accent hover:text-foreground focus-visible:bg-accent';
  protected readonly user = this.auth.user;
  protected readonly initials = computed(() => initials(this.user()));
  protected readonly loggingOut = signal<boolean>(false);
  private readonly router = inject(Router);

  /** "Ustawienia ciasteczek": closes the menu and reopens the consent settings. */
  protected openCookieSettings(): void {
    this.menus.close(MENU_ID);
    this.consent.openSettings();
  }

  /** "Wyloguj": ends the session and goes to the home page. */
  protected async logout(): Promise<void> {
    if (this.loggingOut()) return;
    this.loggingOut.set(true);
    try {
      await this.auth.logout();
      this.menus.close(MENU_ID);
      await this.router.navigateByUrl(APP_PATHS.home);
    } finally {
      this.loggingOut.set(false);
    }
  }

  protected onDocumentClick(event: MouseEvent): void {
    // Outside every gear: the panel has one in the mobile and one in the
    // desktop bar, sharing one open state.
    const target = event.target;
    if (
      target instanceof Element &&
      !target.closest(`[data-header-menu="${MENU_ID}"]`)
    ) {
      this.menus.close(MENU_ID);
    }
  }
}
