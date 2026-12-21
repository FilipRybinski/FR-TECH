import { Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCamera,
  lucideHistory,
  lucideHouse,
  lucideSend,
  lucideShieldCheck,
  lucideUsers,
} from '@ng-icons/lucide';
import {
  ADMIN_PATHS,
  AdminApi,
  userCountsQueryOptions,
} from '@fr-tech/admin/data-access';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery } from '@tanstack/angular-query';

import { ADMIN_LINKS, injectPanelNav } from './panel-nav';

/**
 * Mega menu under "Pulpit" in the top bar (admin panel canvas `TopNav`):
 * every link of the sidebar, with descriptions. The modules for everybody,
 * the "Administracja" column and a quick action for administrators.
 */
@Component({
  selector: 'app-mega-menu',
  imports: [RouterLink, TranslocoDirective, NgIcon],
  viewProviders: [
    provideIcons({
      lucideCamera,
      lucideHistory,
      lucideHouse,
      lucideSend,
      lucideShieldCheck,
      lucideUsers,
    }),
  ],
  templateUrl: './mega-menu.html',
  host: { role: 'region', '[attr.aria-label]': 'label()' },
})
export class MegaMenu {
  /** Accessible name of the region. */
  readonly label = input.required<string>();
  /** A link was chosen: the menu closes. */
  readonly navigated = output<void>();

  private readonly nav = injectPanelNav();
  private readonly api = inject(AdminApi);

  protected readonly showDashboard = this.nav.showDashboard;
  /** Modules except Administracja: administrators get their own column. */
  protected readonly modules = computed(() =>
    this.nav.modules().filter((module) => module.key !== 'admin'),
  );
  protected readonly showAdmin = this.nav.showAdmin;
  protected readonly adminLinks = ADMIN_LINKS;
  protected readonly dashboardPath = APP_PATHS.dashboard;
  protected readonly adminPaths = ADMIN_PATHS;

  /** Badge "N nowe" at "Użytkownicy": accounts waiting for confirmation. */
  protected readonly counts = injectQuery(() => ({
    ...userCountsQueryOptions(this.api),
    enabled: this.showAdmin(),
  }));
}
