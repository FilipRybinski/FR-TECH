import type { Route } from '@angular/router';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';

import { HOME_SCOPE } from './home-keys';

/** /app/dashboard: the tile dashboard (docs/ARCHITECTURE.md § 4). */
export const homeRoutes: Route[] = [
  {
    path: '',
    title: 'titles.dashboard',
    providers: [
      provideI18nScope(HOME_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    loadComponent: () =>
      import('./home/dashboard-home-page').then((m) => m.DashboardHomePage),
  },
];
