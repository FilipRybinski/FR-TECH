import { inject } from '@angular/core';
import { type CanMatchFn, type Route, Router } from '@angular/router';
import { adminGuard, AuthStore, moduleGuard } from '@fr-tech/auth/data-access';
import { NotFoundContent } from '@fr-tech/shared/ui-layout';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';
import { APP_PATHS } from '@fr-tech/shared/util-models';

import { DASHBOARD_SCOPE } from './dashboard-keys';
import { PreferencesPage } from './preferences-page/preferences-page';
import { DashboardShell } from './shell/dashboard-shell';

/**
 * The dashboard can be taken away by an administrator (`deniedModules`): the
 * user goes to the preferences, which every account keeps.
 */
const dashboardAllowed: CanMatchFn = () =>
  inject(AuthStore).deniedModules().includes('dashboard')
    ? inject(Router).parseUrl(APP_PATHS.preferences)
    : true;

/**
 * Routes of /app. The app protects them with authGuard on its `app` route,
 * so guests do not even download this code. Modules come from the registry
 * (`@fr-tech/dashboard/data-access-layout`, docs/ARCHITECTURE.md § 4).
 */
export const dashboardRoutes: Route[] = [
  {
    path: '',
    component: DashboardShell,
    providers: [
      provideI18nScope(DASHBOARD_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        canMatch: [dashboardAllowed],
        loadChildren: () =>
          import('@fr-tech/dashboard/feature-home').then((m) => m.homeRoutes),
      },
      {
        path: 'preferences',
        component: PreferencesPage,
        title: 'titles.preferences',
      },
      {
        // Inbox of administrator messages: not a module, so no moduleGuard and
        // no entry in `deniedModules` (decision D6); the bell links here.
        path: 'notifications',
        title: 'titles.notifications',
        loadChildren: () =>
          import('@fr-tech/notifications/feature-inbox').then(
            (m) => m.inboxRoutes,
          ),
      },
      {
        // Account settings under the gear (docs/ARCHITECTURE.md § 3.2): every account has them.
        path: 'settings',
        loadChildren: () =>
          import('@fr-tech/account/feature-settings').then(
            (m) => m.settingsRoutes,
          ),
      },
      {
        // "Zbiórka zdjęć": flag `photoDrop` and not in `deniedModules`.
        path: 'photo-drop',
        canMatch: [moduleGuard('photo-drop', 'photoDrop')],
        loadChildren: () =>
          import('@fr-tech/photo-drop/feature-owner').then(
            (m) => m.photoDropRoutes,
          ),
      },
      {
        // Admin panel: role Administrator and flag `management` (HANDOFF 2026-12-06, D6).
        path: 'admin',
        canMatch: [adminGuard],
        loadChildren: () =>
          import('@fr-tech/admin/feature-admin').then((m) => m.adminRoutes),
      },
      {
        // Unknown address (also an admin or module page this user may not open): the same page for all.
        path: '**',
        title: 'titles.notFound',
        component: NotFoundContent,
      },
    ],
  },
];
