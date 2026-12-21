import type { ScopedKey } from '@fr-tech/shared/util-models';

import type homePl from '../i18n/pl.json';

export const HOME_SCOPE = 'home';
export type HomeKey = ScopedKey<typeof HOME_SCOPE, typeof homePl>;
