import { scopedKeyGuard } from '@fr-tech/shared/util-i18n';
import type { ScopedKey } from '@fr-tech/shared/util-models';

import adminPl from '../i18n/pl.json';

export const ADMIN_SCOPE = 'admin';
/** Keys of the admin translation file, with the scope (e.g. `admin.users.title`). */
export type AdminKey = ScopedKey<typeof ADMIN_SCOPE, typeof adminPl>;

/** Type guard for AdminKey, checked against the translation file. */
export const isAdminKey = scopedKeyGuard(ADMIN_SCOPE, adminPl);
