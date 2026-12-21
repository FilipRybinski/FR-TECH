import { computed, inject, type Signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { ADMIN_PATHS } from '@fr-tech/admin/data-access';
import { AuthStore } from '@fr-tech/auth/data-access';
import {
  type AppModuleDef,
  injectAvailableModules,
} from '@fr-tech/dashboard/data-access-layout';
import { FeatureFlags } from '@fr-tech/shared/data-access-feature-flags';
import { filter, map } from 'rxjs';

import type { DashboardKey } from '../dashboard-keys';

/** A link of the "Administracja" section (sidebar and mega menu). */
export interface AdminLink {
  link: string;
  icon: string;
  label: DashboardKey;
  description: DashboardKey;
  exact: boolean;
}

/** "Administracja" section (admin panel canvas `Main`, `TopNav`). */
export const ADMIN_LINKS: readonly AdminLink[] = [
  {
    link: ADMIN_PATHS.home,
    icon: 'lucideShieldCheck',
    label: 'dashboard.sidebar.admin.home',
    description: 'dashboard.megaMenu.admin.home',
    exact: true,
  },
  {
    link: ADMIN_PATHS.users,
    icon: 'lucideUsers',
    label: 'dashboard.sidebar.admin.users',
    description: 'dashboard.megaMenu.admin.users',
    exact: false,
  },
  {
    link: ADMIN_PATHS.compose,
    icon: 'lucideSend',
    label: 'dashboard.sidebar.admin.compose',
    description: 'dashboard.megaMenu.admin.compose',
    exact: false,
  },
  {
    link: ADMIN_PATHS.sent,
    icon: 'lucideHistory',
    label: 'dashboard.sidebar.admin.sent',
    description: 'dashboard.megaMenu.admin.sent',
    exact: false,
  },
];

export interface PanelNav {
  /** "Pulpit", unless an administrator took it away from this user. */
  showDashboard: Signal<boolean>;
  /** Modules this user can open (flag, `deniedModules`, role): docs/ARCHITECTURE.md § 4. */
  modules: Signal<readonly AppModuleDef[]>;
  /** Administrators see the admin section while the `management` flag is on (D6). */
  showAdmin: Signal<boolean>;
  /** The user is in /app/admin/**: the sidebar shows the admin sub-pages. */
  inAdmin: Signal<boolean>;
}

/** The links of the panel: the same in the sidebar and in the "Pulpit" mega menu. */
export function injectPanelNav(): PanelNav {
  const auth = inject(AuthStore);
  const flags = inject(FeatureFlags);
  const router = inject(Router);
  const management = flags.enabled('management');
  const url = toSignal(
    router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => router.url),
    ),
    { initialValue: router.url },
  );
  return {
    showDashboard: computed(() => !auth.deniedModules().includes('dashboard')),
    modules: injectAvailableModules(),
    showAdmin: computed(() => auth.isAdmin() && management()),
    inAdmin: computed(() => url().startsWith(ADMIN_PATHS.home)),
  };
}
