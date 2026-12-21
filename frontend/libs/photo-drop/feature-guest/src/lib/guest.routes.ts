import type { Route } from '@angular/router';
import { provideI18nScope } from '@fr-tech/shared/util-i18n';

import { GUEST_SCOPE } from './guest-keys';

/** /e/:code: the anonymous guest page of a photo drop (§ 3.2). The app puts `publicGuard` on it. */
export const guestRoutes: Route[] = [
  {
    path: ':code',
    title: 'titles.guestUpload',
    providers: [
      provideI18nScope(GUEST_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
    loadComponent: () => import('./page/guest-page').then((m) => m.GuestPage),
  },
];
