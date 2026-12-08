import type { Route } from '@angular/router';
import { provideI18nScope } from '@myapp/shared/util-i18n';

import { AccountPage } from './actions/account-page';
import { ProfilePage } from './profile/profile-page';
import { SecurityPage } from './security/security-page';
import { SETTINGS_SCOPE } from './settings-keys';
import { SettingsShell } from './shell/settings-shell';

/**
 * `/app/settings` (docs/archive/ACCOUNT-SETTINGS.md § 1): tabs as child routes. The
 * dashboard loads these lazily inside /app, which is behind authGuard.
 */
export const settingsRoutes: Route[] = [
  {
    path: '',
    component: SettingsShell,
    providers: [
      provideI18nScope(SETTINGS_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'profile' },
      { path: 'profile', component: ProfilePage, title: 'titles.settings' },
      { path: 'security', component: SecurityPage, title: 'titles.settings' },
      { path: 'account', component: AccountPage, title: 'titles.settings' },
    ],
  },
];
