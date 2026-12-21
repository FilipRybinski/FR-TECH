import { scopedKeyGuard } from '@fr-tech/shared/util-i18n';
import type { ScopedKey } from '@fr-tech/shared/util-models';

import photoDropPl from '../i18n/pl.json';

export const PHOTO_DROP_SCOPE = 'photoDrop';
/** Keys of the module's translation file, with the scope (`photoDrop.list.title`). */
export type PhotoDropKey = ScopedKey<
  typeof PHOTO_DROP_SCOPE,
  typeof photoDropPl
>;

export const isPhotoDropKey = scopedKeyGuard(PHOTO_DROP_SCOPE, photoDropPl);
