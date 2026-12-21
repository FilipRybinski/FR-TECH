import {
  Component,
  computed,
  inject,
  input,
  model,
  output,
} from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCamera,
  lucideChevronsLeft,
  lucideChevronsRight,
  lucideHouse,
  lucideLogOut,
  lucideHistory,
  lucidePin,
  lucideSend,
  lucideShieldCheck,
  lucideUsers,
} from '@ng-icons/lucide';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  type AppModuleDef,
  DashboardLayoutStore,
} from '@fr-tech/dashboard/data-access-layout';
import { LanguageToggle, Logo, ThemeToggle } from '@fr-tech/shared/ui';
import type { CommonKey } from '@fr-tech/shared/util-i18n';
import { APP_PATHS, type NavLink } from '@fr-tech/shared/util-models';
import { ZardAvatarComponent } from '@zard/components/avatar';

import { ADMIN_LINKS, injectPanelNav } from '../nav/panel-nav';
import { initials } from '../user-display';

/**
 * Sidebar content: logo, "Pulpit", the modules with pins (design `Sidebar`,
 * docs/ARCHITECTURE.md § 4), the admin sub-pages inside /app/admin,
 * theme and language, profile. Collapsed (SPEC § 4.5): icons only, each with
 * a title and aria-label. In the mobile sheet (not collapsible) the pins are
 * 44 × 44 and always visible.
 */
@Component({
  selector: 'app-sidebar',
  imports: [
    RouterLink,
    RouterLinkActive,
    TranslocoDirective,
    NgIcon,
    LanguageToggle,
    Logo,
    ThemeToggle,
    ZardAvatarComponent,
  ],
  viewProviders: [
    provideIcons({
      lucideCamera,
      lucideChevronsLeft,
      lucideChevronsRight,
      lucideHouse,
      lucideLogOut,
      lucideHistory,
      lucidePin,
      lucideSend,
      lucideShieldCheck,
      lucideUsers,
    }),
  ],
  templateUrl: './app-sidebar.html',
  host: { class: 'flex h-full flex-col bg-sidebar text-sidebar-foreground' },
})
export class AppSidebar {
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  /** Shows the "Zwiń menu" / "Rozwiń menu" button (desktop only, not in the mobile sheet). */
  readonly collapsible = input(false);
  /** Public pages (About, Contact) shown at the end of the list; used by the mobile sheet. */
  readonly siteLinks = input<readonly NavLink<CommonKey>[]>([]);
  /** Icons only, 76 px wide. */
  readonly collapsed = model(false);

  /** Emits after a navigation link was used (the mobile sheet closes). */
  readonly navigated = output<void>();

  private readonly nav = injectPanelNav();
  private readonly layout = inject(DashboardLayoutStore);
  protected readonly showDashboard = this.nav.showDashboard;
  protected readonly modules = this.nav.modules;
  protected readonly showAdminLinks = computed(
    () => this.nav.showAdmin() && this.nav.inAdmin(),
  );
  protected readonly adminLinks = ADMIN_LINKS;
  protected readonly dashboardPath = APP_PATHS.dashboard;
  /** Pins only make sense while the user has a dashboard. */
  protected readonly canPin = this.showDashboard;
  /** Empty dashboard: the pin of the first module shows at once as a hint (§ 2.1). */
  protected readonly hintKey = computed(() =>
    this.layout.loaded() && this.layout.pinnedKeys().size === 0
      ? (this.modules()[0]?.key ?? null)
      : null,
  );
  protected readonly pinned = this.layout.pinnedKeys;
  protected readonly user = this.auth.user;
  protected readonly initials = computed(() => initials(this.user()));

  constructor() {
    void this.layout.ensureLoaded();
  }

  protected togglePin(module: AppModuleDef): void {
    this.layout.toggle(module.key);
  }

  protected async logout(): Promise<void> {
    await this.auth.logout();
    this.navigated.emit();
    await this.router.navigateByUrl(APP_PATHS.home);
  }
}
