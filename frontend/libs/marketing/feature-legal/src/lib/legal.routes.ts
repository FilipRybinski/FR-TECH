import type { Route } from '@angular/router';
import { provideI18nScope, type TitleKey } from '@fr-tech/shared/util-i18n';

import { LEGAL_SCOPE } from './legal-keys';
import { TermsPage } from './terms-page/terms-page';

const title: TitleKey = 'titles.terms';

export const legalRoutes: Route[] = [
  {
    path: '',
    component: TermsPage,
    title,
    providers: [
      provideI18nScope(LEGAL_SCOPE, {
        pl: () => import('../i18n/pl.json'),
        en: () => import('../i18n/en.json'),
      }),
    ],
  },
];
