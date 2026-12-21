import type { Route } from '@angular/router';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';

import { INBOX_SCOPE } from './inbox-keys';

/**
 * Route of /app/notifications. The dashboard shell mounts it (and gives it the
 * page title); the app already protects /app with authGuard. The inbox is not
 * a module: no module guard (decision D6).
 */
export const inboxRoutes: Route[] = [
  {
    path: '',
    providers: [
      provideI18nScope(INBOX_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    loadComponent: () =>
      import('./inbox-page/inbox-page').then((m) => m.InboxPage),
  },
];
