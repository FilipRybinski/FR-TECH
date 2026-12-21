import type { Route } from '@angular/router';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';

import { ADMIN_SCOPE } from './admin-keys';

/**
 * Routes of /app/admin. The dashboard protects them with adminGuard (role
 * Administrator + flag `management`), so other users do not download them.
 */
export const adminRoutes: Route[] = [
  {
    path: '',
    providers: [
      provideI18nScope(ADMIN_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'titles.admin',
        loadComponent: () =>
          import('./home/admin-home').then((m) => m.AdminHome),
      },
      {
        path: 'messages/new',
        title: 'titles.adminCompose',
        loadComponent: () =>
          import('./compose/compose-page').then((m) => m.ComposePage),
      },
      {
        path: 'sent',
        title: 'titles.adminSent',
        loadComponent: () => import('./sent/sent-page').then((m) => m.SentPage),
      },
      {
        path: 'users',
        title: 'titles.adminUsers',
        loadComponent: () =>
          import('./users/users-page').then((m) => m.UsersPage),
      },
      {
        path: 'email-deliveries',
        title: 'titles.adminEmailDeliveries',
        loadComponent: () =>
          import('./email-deliveries/email-deliveries-page').then(
            (m) => m.EmailDeliveriesPage,
          ),
      },
      {
        path: 'users/:id',
        title: 'titles.adminUser',
        loadComponent: () =>
          import('./user-detail/user-detail-page').then(
            (m) => m.UserDetailPage,
          ),
      },
      { path: '**', redirectTo: '' },
    ],
  },
];
