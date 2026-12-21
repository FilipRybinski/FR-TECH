import type { ScopedKey } from '@fr-tech/shared/util-models';

import type guestPl from '../i18n/pl.json';

export const GUEST_SCOPE = 'guest';
export type GuestKey = ScopedKey<typeof GUEST_SCOPE, typeof guestPl>;
