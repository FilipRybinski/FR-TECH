import {
  Component,
  computed,
  effect,
  inject,
  type ElementRef,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  NavigationEnd,
  Router,
  RouterLink,
  RouterOutlet,
} from '@angular/router';
import { filter, map } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideMenu, lucideX } from '@ng-icons/lucide';
import { Logo } from '@fr-tech/shared/ui';
import { HeaderActions } from '@fr-tech/shared/ui-layout';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';
import { ZardSheetComponent } from '@zard/components/sheet';

import { GearMenu } from '../gear-menu/gear-menu';
import { MegaMenu } from '../nav/mega-menu';
import { TwoFactorBanner } from '../two-factor-banner/two-factor-banner';
import { AppSidebar } from '../sidebar/app-sidebar';
import {
  readSidebarCollapsed,
  writeSidebarCollapsed,
} from '../sidebar/sidebar-storage';

/** How long the mega menu stays open after the pointer leaves it. */
const CLOSE_DELAY_MS = 150;

/**
 * Layout of /app: full-height sidebar on the left (from 640 px), collapsible
 * to icons (state in localStorage); above the
 * content the centered navigation with the bell and the gear on the right.
 * No theme or language toggle in the top bar: they are in the sidebar and in
 * the preferences (SPEC § 4.9).
 * Below 640 px a top bar (menu, logo, bell, gear); the menu opens the
 * sidebar in a sheet (theme and language are there).
 */
@Component({
  selector: 'app-dashboard-shell',
  imports: [
    RouterLink,
    RouterOutlet,
    TranslocoDirective,
    NgIcon,
    Logo,
    AppSidebar,
    GearMenu,
    HeaderActions,
    ZardSheetComponent,
    MegaMenu,
    TwoFactorBanner,
  ],
  viewProviders: [provideIcons({ lucideChevronDown, lucideMenu, lucideX })],
  templateUrl: './dashboard-shell.html',
  host: {
    class: 'flex min-h-dvh bg-background text-foreground',
    '(document:pointerdown)': 'onPointerDown($event)',
    '(keydown.escape)': 'closeMega(true)',
    '(focusout)': 'onFocusOut($event)',
  },
})
export class DashboardShell {
  private readonly router = inject(Router);
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => this.router.url),
    ),
    { initialValue: this.router.url },
  );
  /**
   * The photo drop screens need the width of the tablet (768 px): there the menu is a drawer
   * (the top bar of the phone) and does not reserve a column. Other routes keep the sidebar from 640 px.
   */
  protected readonly drawerOnTablet = computed(() =>
    this.url().startsWith(APP_PATHS.photoDrop),
  );
  protected readonly menuOpen = signal<boolean>(false);
  protected readonly sidebarCollapsed = signal<boolean>(readSidebarCollapsed());
  /** Logo: the signed-in user's start page (the landing page would redirect here anyway). */
  protected readonly homePath = APP_PATHS.dashboard;

  /**
   * Public pages a signed-in user can open. No links to the landing page
   * (Start, Offer): it is for guests and redirects back to the dashboard.
   */
  protected readonly navItems: readonly NavLink<CommonKey>[] = [
    { labelKey: 'nav.dashboard', link: APP_PATHS.dashboard },
    { labelKey: 'nav.about', link: APP_PATHS.cv },
    { labelKey: 'nav.contact', link: APP_PATHS.cv, fragment: 'contact' },
  ];

  /** Public pages shown in the mobile menu, which replaces the top bar below 640 px. */
  protected readonly siteLinks = this.navItems.filter(
    (item) => item.link !== APP_PATHS.dashboard,
  );

  /** Mega menu of "Pulpit": opens on hover, or with the chevron (click, keyboard, touch). */
  protected readonly megaOpen = signal<boolean>(false);
  private readonly navRow =
    viewChild.required<ElementRef<HTMLElement>>('navRow');
  private readonly megaToggle =
    viewChild<ElementRef<HTMLButtonElement>>('megaToggle');
  private closeTimer: ReturnType<typeof setTimeout> | undefined;

  /** The pointer opened the menu: the click that follows must not close it. */
  private openedByHover = false;

  protected openMega(): void {
    clearTimeout(this.closeTimer);
    if (!this.megaOpen()) this.openedByHover = true;
    this.megaOpen.set(true);
  }

  /** Leaving the trigger or the panel: a short delay lets the pointer cross the gap. */
  protected scheduleClose(): void {
    clearTimeout(this.closeTimer);
    this.closeTimer = setTimeout(() => {
      this.openedByHover = false;
      this.megaOpen.set(false);
    }, CLOSE_DELAY_MS);
  }

  protected toggleMega(): void {
    clearTimeout(this.closeTimer);
    if (this.openedByHover) {
      this.openedByHover = false;
      this.megaOpen.set(true);
      return;
    }
    this.megaOpen.update((open) => !open);
  }

  /** Escape returns focus to the chevron; choosing a link just closes. */
  protected closeMega(restoreFocus: boolean): void {
    clearTimeout(this.closeTimer);
    this.openedByHover = false;
    if (!this.megaOpen()) return;
    this.megaOpen.set(false);
    if (restoreFocus) this.megaToggle()?.nativeElement.focus();
  }

  /** Focus leaving the trigger and the panel (Tab) closes the menu. */
  protected onFocusOut(event: FocusEvent): void {
    if (!this.megaOpen()) return;
    const next = event.relatedTarget;
    if (next instanceof Node && this.navRow().nativeElement.contains(next))
      return;
    if (next !== null) this.closeMega(false);
  }

  protected onPointerDown(event: PointerEvent): void {
    const target = event.target;
    if (target instanceof Node && this.navRow().nativeElement.contains(target))
      return;
    this.closeMega(false);
  }

  constructor() {
    effect(() => writeSidebarCollapsed(this.sidebarCollapsed()));
  }
}
