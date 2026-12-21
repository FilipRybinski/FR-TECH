import { apiErrorCode } from '@fr-tech/shared/util-config';

import { isPhotoDropKey, type PhotoDropKey } from '../photo-drop-keys';

const CLOUD_CODES = new Set([
  'TOKEN_INVALID',
  'SCOPE_MISMATCH',
  'ADMIN_POLICY',
  'STORAGE_FULL',
  'FOLDER_FAILED',
  'STORAGE_FAILED',
]);

/** Message key for an organizer API error (the page shows it itself). */
export function errorKey(error: unknown): PhotoDropKey {
  const code = apiErrorCode(error);
  if (code && CLOUD_CODES.has(code)) return 'photoDrop.errors.cloud';
  const key = `photoDrop.errors.${code ?? ''}`;
  return isPhotoDropKey(key) ? key : 'photoDrop.errors.generic';
}
